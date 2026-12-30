// V1 — synchronous integration and shared model sketch. Uncompiled.
// Matches ApiIntegrationBase V1, BrowserIntegrationBase V4 and the approved providers.
// Registry supplies Db and Definition, and projects input files/history into registered types.
// ConversationDb is the existing persistence logic's successor, not implemented here.
// Keep current app-level activity/history metadata and file importing; the models show
// only the members used by the integration boundary and durable conversation replay.
// Its observer is attached before Create/Load/Send: Running inserts one turn; completed
// Respond commits that turn and the conversation's provider state together; Failed/Stopped
// finalize the same row. Partial Respond events are UI/in-memory only, never per-token writes.
// A stopped/failed turn is not the previous completed turn. Only accepted Respond data may
// be persisted; on Stop do not persist late mutations made by a still-running provider.
// The external runtime owns workers, operation admission, subscription and disposal.
// Completed is an idle, reusable instance. Stopped, Failed and Disposed are terminal.
// Existing IntegrationConnection (string Id), IntegrationLimits and IntegrationOutputFile stay.
// OAuth V1's Authentication constructor must use the existing string connection ID.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using Mezhs.Integrations.Models;

namespace Mezhs.Integrations
{
    public abstract class IntegrationBase : IDisposable
    {
        protected IntegrationBase(IntegrationConnection connection)
        {
            Connection = connection;
            _stop = new CancellationTokenSource();
            StopToken = _stop.Token;
        }

        public IntegrationConnection Connection { get; }
        public Guid? Id => Conversation?.Id;
        public Conversation? Conversation { get; private set; }
        public Turn? Turn { get; private set; } // In flight, including its terminal notification.
        internal ConversationDb Db { private get; set; } = null!;
        internal IntegrationAttribute Definition { private get; set; } = null!;

        // The registry supplies the concrete models. The DB projects existing conversation
        // state for this connection, resolves LastTurn, and starts fresh provider state
        // on a connection switch. The local conversation ID stays the same.
        public Guid Create(Guid? id = null)
        {
            Conversation = Db.Create(id ?? Guid.CreateVersion7(), Connection.Id, Definition.ConversationType);
            return Conversation.Id;
        }

        public Guid Load(Guid id)
        {
            Conversation = Db.Load(id, Connection.Id, Definition.ConversationType);
            return Conversation.Id;
        }

        public enum eStatus { Ready, Running, Completed, Stopped, Failed, Disposed }
        private volatile eStatus _status = eStatus.Ready;
        public eStatus Status => _status;
        public bool IsAlive => Status is eStatus.Ready or eStatus.Running or eStatus.Completed;
        public event EventHandler? StatusChange;
        protected virtual void OnStatusChange(EventArgs e) => StatusChange?.Invoke(this, e);

        // Stop and Respond can arrive from different threads. Serialize publication, not work.
        private readonly object _events = new();
        private CancellationTokenSource? _stop;
        protected CancellationToken StopToken { get; }
        private string _published = "";
        private int _fragmentNr;

        public Turn Send(IntegrationRequest request)
        {
            Turn? turn = null;
            try
            {
                lock (_events)
                {
                    if (!IsAlive) throw new OperationCanceledException(StopToken);
                    if (Conversation is null) Create();
                    turn = (Turn)Activator.CreateInstance(Definition.TurnType)!;
                    turn.Id = request.TurnId;
                    turn.ConversationId = Conversation!.Id;
                    turn.ConnectionId = Connection.Id;
                    turn.Request = request;
                    turn.ParentTurnId = Conversation.LastTurnId;
                    turn.StartedAt = DateTimeOffset.UtcNow;
                    turn.Status = eStatus.Running;
                    Turn = turn;
                    _published = "";
                    _fragmentNr = 0;
                    SetStatus(eStatus.Running);
                }

                if (IsAlive) InternalSend(request);
                if (Status == eStatus.Running)
                    throw new InvalidDataException("Integration returned without a completed response.");
                return turn;
            }
            catch (Exception error)
            {
                if (turn is not null && Terminate(eStatus.Failed, error) is eStatus.Stopped or eStatus.Disposed)
                    return turn; // Cancellation/closure won. Ignore the late provider result/error.
                throw;
            }
            finally { lock (_events) Turn = null; }
        }

        public IReadOnlyList<Model> GetModels()
        {
            StopToken.ThrowIfCancellationRequested();
            return InternalGetModels();
        }

        protected abstract void InternalSend(IntegrationRequest request);
        protected abstract IReadOnlyList<Model> InternalGetModels();

        public event EventHandler<RespondEventArgs>? Respond;
        protected void OnRespond(Turn turn, bool isComplete = false)
        {
            lock (_events)
            {
                if (Status != eStatus.Running) return;
                var fragment = turn.Message.StartsWith(_published, StringComparison.Ordinal)
                    ? turn.Message[_published.Length..] : ""; // Message always wins, including revisions.
                _published = turn.Message;
                ++_fragmentNr;
                if (isComplete)
                {
                    turn.Status = eStatus.Completed;
                    turn.CompletedAt = DateTimeOffset.UtcNow;
                    Conversation!.LastTurnId = turn.Id;
                    Conversation.LastTurn = turn;
                    Conversation.UpdatedAt = turn.CompletedAt.Value;
                }

                Respond?.Invoke(this, new RespondEventArgs
                {
                    TurnId = turn.Id,
                    Turn = turn,
                    Fragment = fragment,
                    FragmentNr = _fragmentNr,
                    Message = turn.Message,
                    IsComplete = isComplete,
                    Data = turn.Data.Count == 0 ? null : JsonSerializer.SerializeToElement(turn.Data)
                });
                // The final event must reach the observer BEFORE the status changes
                // and the runtime detaches the response handler.
                if (isComplete && Status == eStatus.Running) SetStatus(eStatus.Completed);
            }
        }

        public class RespondEventArgs : EventArgs
        {
            public required Guid TurnId { get; init; }
            public required Turn Turn { get; init; } // Same model, not a second response object.
            public string Fragment { get; internal set; } = "";
            public int FragmentNr { get; internal set; }
            public string Message { get; internal set; } = "";
            public bool IsComplete { get; internal set; }
            public JsonElement? Data { get; internal set; }
        }

        // Stop is terminal for this instance. ApiIntegrationBase consumes StopToken;
        // unsupported operations may continue, but no further response is published.
        public virtual void Stop() => Terminate(eStatus.Stopped);
        public virtual void Dispose() => Terminate(eStatus.Disposed);

        private eStatus Terminate(eStatus status, Exception? error = null)
        {
            try
            {
                lock (_events)
                {
                    if (Status == eStatus.Disposed || (status != eStatus.Disposed && !IsAlive)) return Status;
                    if (Turn is { } turn && (turn.Status == eStatus.Running ||
                        (status == eStatus.Failed && Status == eStatus.Running)))
                    {
                        turn.Status = status == eStatus.Disposed ? eStatus.Stopped : status;
                        turn.CompletedAt = DateTimeOffset.UtcNow;
                        turn.Error = error?.Message;
                    }
                    SetStatus(status);
                    return Status;
                }
            }
            finally
            {
                // Cache the token at construction. Only one terminal caller cancels/releases
                // the source; cancellation callbacks run outside the publication lock.
                using var stop = Interlocked.Exchange(ref _stop, null);
                stop?.Cancel();
            }
        }

        private void SetStatus(eStatus status)
        {
            if (_status == status) return;
            _status = status;
            OnStatusChange(EventArgs.Empty);
        }
    }

    public sealed record IntegrationRequest
    {
        public Guid TurnId { get; init; } = Guid.CreateVersion7();
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
        public required Model Model { get; init; }
        public string Message { get; init; } = "";
        public IReadOnlyList<Models.File> Files { get; init; } = [];
        public string? Instructions { get; init; }
        public IReadOnlyList<IntegrationTool> Tools { get; init; } = [];
        public IReadOnlyList<IntegrationToolResult> ToolResults { get; init; } = [];
        [JsonIgnore] public IReadOnlyList<Turn> History { get; init; } = [];
        public string Origin { get; init; } = "human";
        public Guid? ReplayOfTurnId { get; init; }
    }

    public sealed record IntegrationTool(string Name, string Description, JsonNode Parameters);
    public sealed record IntegrationToolResult(string CallId, string Output);

    // Extend the current attribute rather than introducing a second provider registry.
    // ChatGPT Account declares all three types; OAuth declares only TurnType.
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class IntegrationAttribute(string type) : Attribute
    {
        public string Type { get; } = type;
        public System.Type ConversationType { get; set; } = typeof(Conversation);
        public System.Type TurnType { get; set; } = typeof(Turn);
        public System.Type FileType { get; set; } = typeof(Models.File);
    }

    public static class ModelDataExtensions
    {
        public static T? GetValue<T>(this JsonObject data, string key) =>
            data[key] is { } value ? value.Deserialize<T>() : default;
        public static void SetValue<T>(this JsonObject data, string key, T value) =>
            data[key] = JsonSerializer.SerializeToNode(value);
    }
}

namespace Mezhs.Integrations.Models
{
    // Retain existing category/title/time metadata and connection-scoped provider data.
    public class Conversation
    {
        public Guid Id { get; set; }
        public Guid? LastTurnId { get; set; }
        [JsonIgnore] public Turn? LastTurn { get; set; }
        public string? Title { get; set; }
        public string? CategoryId { get; set; }
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
        public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
        public JsonObject Data { get; set; } = new(); // Provider state scoped by Connection.Id.
    }

    public class Turn
    {
        public Guid Id { get; set; }
        public Guid ConversationId { get; set; }
        public string ConnectionId { get; set; } = "";
        public Guid? ParentTurnId { get; set; }
        public IntegrationRequest Request { get; set; } = null!;
        public string Message { get; set; } = "";
        public JsonObject Data { get; set; } = new();
        public IntegrationBase.eStatus Status { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
        public string? Error { get; set; }
        [JsonIgnore] public DateTimeOffset CreatedAt => Request.CreatedAt;
        // Download paths are transient. ConversationDb imports them into the existing
        // file store and persists durable IDs, not temporary filenames or duplicate bytes.
        [JsonIgnore] public IReadOnlyList<IntegrationOutputFile> Files { get; set; } = [];
        public IReadOnlyList<string> FileIds { get; set; } = [];
    }

    public class Model
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public JsonObject Data { get; init; } = new();
        public static IEnumerable<Model> Normalize(IEnumerable<Model> models) => models
            .Where(m => !string.IsNullOrWhiteSpace(m.Id) && !string.IsNullOrWhiteSpace(m.Name))
            .DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase);
    }

    public class File
    {
        public string Id { get; set; } = "";
        [JsonIgnore] public string Path { get; set; } = ""; // Resolved from durable ID on load.
        public string Name { get; set; } = "";
        public string Mime { get; set; } = "application/octet-stream";
        public long Size { get; set; }
        public int? ImageWidth { get; set; }
        public int? ImageHeight { get; set; }
        [JsonIgnore] public bool IsImage => Mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        public JsonObject Data { get; set; } = new();
    }
}
