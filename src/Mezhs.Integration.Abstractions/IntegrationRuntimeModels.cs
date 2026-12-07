using System.Net.Http;
using System.Text.Json;

namespace Mezhs.Integrations;

// One context per operation/chat; the connection-scoped integration never owns a mutable ChatId.
// History is queried only by providers that actually need it.
public sealed class ChatContext
{
    private readonly Func<int?, int?, bool, CancellationToken,
        Task<IReadOnlyList<ChatMessage>>> _getHistory;

    public ChatContext(
        string id,
        string connectionId,
        string? providerId,
        Func<int?, int?, bool, CancellationToken, Task<IReadOnlyList<ChatMessage>>> getHistory,
        string? remoteParentMessageId = null,
        string? remoteChatUrl = null,
        bool restoreConversation = false,
        Action<IntegrationActivity>? reportActivity = null,
        Action<IntegrationAdmissionWaitReason?>? reportAdmissionWait = null)
    {
        Id = id;
        ConnectionId = connectionId;
        ProviderId = providerId;
        RemoteParentMessageId = remoteParentMessageId;
        RemoteChatUrl = remoteChatUrl;
        RestoreConversation = restoreConversation;
        ReportActivity = reportActivity;
        ReportAdmissionWait = reportAdmissionWait;
        _getHistory = getHistory ?? throw new ArgumentNullException(nameof(getHistory));
    }

    public string Id { get; }
    public string ConnectionId { get; }
    public string? ProviderId { get; }
    // The current ChatGPT continuation still requires a remote parent message in addition
    // to the conversation ID. These are per-chat+connection values, not integration state.
    public string? RemoteParentMessageId { get; }
    public string? RemoteChatUrl { get; }
    public bool RestoreConversation { get; }
    public Action<IntegrationActivity>? ReportActivity { get; }
    public Action<IntegrationAdmissionWaitReason?>? ReportAdmissionWait { get; }

    internal ChatContext ForConversationRestore() =>
        new(Id, ConnectionId, providerId: null, _getHistory, restoreConversation: true,
            reportActivity: ReportActivity, reportAdmissionWait: ReportAdmissionWait);

    public Task<IReadOnlyList<ChatMessage>> GetHistoryAsync(
        int? limit = null,
        int? offset = null,
        bool fromStart = true,
        CancellationToken cancellationToken = default)
    {
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (offset < 0)
            throw new ArgumentOutOfRangeException(nameof(offset));
        cancellationToken.ThrowIfCancellationRequested();
        return _getHistory(limit, offset, fromStart, cancellationToken);
    }
}

public sealed record ChatMessage(
    string MessageId,
    string ConnectionId,
    string Role,
    string Content,
    bool Completed,
    DateTimeOffset CreatedAt,
    string? Model = null);

public sealed record PromptRequest(
    string MessageId,
    string Text,
    string? Model,
    IReadOnlyList<IntegrationInputFile> Files);

public sealed record PromptResult(
    string Text,
    string MessageId,
    string Model,
    string? ProviderId = null,
    IReadOnlyList<IntegrationOutputFile>? Files = null,
    string? RemoteParentMessageId = null,
    string? RemoteChatUrl = null,
    JsonElement? Data = null);

// No generic persistent state, feature-flag matrix, or second browser/session owner.
public abstract class IntegrationBase(
    IntegrationConnection connection,
    IIntegrationHost host) : IAsyncDisposable
{
    private static readonly TimeSpan ModelCacheLifetime = TimeSpan.FromMinutes(5);
    private readonly object _modelCatalogGate = new();
    private (string Scope, Task Load, DateTimeOffset ExpiresAt)? _modelCatalog;
    private (string Scope, string Model, DateTimeOffset ExpiresAt)? _modelPreference;

    public IntegrationConnection Connection { get; } = connection;
    protected IIntegrationHost IntegrationHost { get; } = host;
    public virtual bool AllowFiles => false;

    // Called before Core persists the outgoing message. Providers can supply IDs whose
    // format is required by their protocol, rather than changing stored IDs after send.
    public virtual string CreateMessageId() => "msg_" + Guid.NewGuid().ToString("N");

    public abstract Task<PromptResult> PromptAsync(
        ChatContext chat,
        PromptRequest request,
        CancellationToken cancellationToken = default);

    // Core uses this entry point so provider overrides can release resources before restoration.
    public async Task<PromptResult> PromptWithRecoveryAsync(
        ChatContext chat,
        PromptRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await PromptAsync(chat, request, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = new IntegrationError(exception, nameof(PromptAsync), Attempt: 1,
                SubmissionMayHaveOccurred: exception is not ConversationContinuationRejectedException);
            var action = await HandleErrorAsync(error, cancellationToken);
            if (action != ErrorAction.RestoreConversation || error.SubmissionMayHaveOccurred ||
                string.IsNullOrWhiteSpace(chat.ProviderId))
                throw;

            cancellationToken.ThrowIfCancellationRequested();
            chat.ReportActivity?.Invoke(new IntegrationActivity("warning",
                "The provider conversation is unavailable. Continuing in a new conversation using local history."));
            return await PromptAsync(chat.ForConversationRestore(), request, cancellationToken);
        }
    }

    public virtual Task<IReadOnlyList<IntegrationModel>> GetModelsAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<IntegrationModel>>([new("default", "Default")]);

    protected Task<T> GetCachedModelCatalogAsync<T>(
        string? scope, Func<CancellationToken, Task<T>> load,
        CancellationToken cancellationToken, bool refresh = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (scope is null)
            return load(cancellationToken);

        lock (_modelCatalogGate)
        {
            if (_modelCatalog is { } cached && cached.Scope == scope &&
                cached.Load is Task<T> pending &&
                (!pending.IsCompleted || (!refresh && pending.IsCompletedSuccessfully &&
                    cached.ExpiresAt > DateTimeOffset.UtcNow)))
                return pending.WaitAsync(cancellationToken);

            // A caller can stop waiting without cancelling the shared catalog request.
            var task = load(CancellationToken.None);
            _modelCatalog = (scope, task, DateTimeOffset.UtcNow + ModelCacheLifetime);
            return task.WaitAsync(cancellationToken);
        }
    }

    // Callers supply a scope only when their existing admission policy serializes sends.
    protected async Task ApplyCachedModelPreferenceAsync(
        string? scope, string? model, Func<CancellationToken, Task> apply,
        CancellationToken cancellationToken)
    {
        if (scope is null)
        {
            if (model is not null)
                await apply(cancellationToken);
            return;
        }

        if (_modelPreference is { } cached && cached.Scope == scope && cached.Model == model &&
            cached.ExpiresAt > DateTimeOffset.UtcNow)
            return;

        _modelPreference = null;
        if (model is null)
            return;

        await apply(cancellationToken);
        _modelPreference = (scope, model, DateTimeOffset.UtcNow + ModelCacheLifetime);
    }

    protected virtual Task SetModelAsync(
        ChatContext chat,
        string model,
        CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(model) ||
        string.Equals(model, "default", StringComparison.OrdinalIgnoreCase)
            ? Task.CompletedTask
            : Task.FromException(new NotSupportedException(
                $"Connection '{Connection.Id}' does not support model '{model}'."));

    public virtual Task LoginAsync(CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException(
            $"Connection '{Connection.Id}' does not support account login."));

    public virtual Task OpenBrowserAsync(CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException(
            $"Connection '{Connection.Id}' does not expose an account browser."));

    public virtual Task<JsonElement> DiagnoseAsync(
        string operation,
        JsonElement arguments,
        CancellationToken cancellationToken = default) =>
        Task.FromException<JsonElement>(new NotSupportedException(
            $"Connection '{Connection.Id}' does not expose browser diagnostics."));

    // An operation with uncertain remote submission must never be implicitly replayed.
    protected virtual Task<ErrorAction> HandleErrorAsync(
        IntegrationError error,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(error.Exception is ConversationContinuationRejectedException
            ? ErrorAction.RestoreConversation
            : ErrorAction.Throw);

    // Stop is scoped to an already active local chat/request. Local cancellation is
    // definitive; an attempted provider stop is not remote confirmation.
    public virtual Task<IntegrationStopOutcome> StopAsync(
        string chatId, string messageId, CancellationToken cancellationToken = default) =>
        Task.FromResult(IntegrationStopOutcome.Unsupported);

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed record IntegrationError(
    Exception Exception,
    string Operation,
    int Attempt,
    bool SubmissionMayHaveOccurred);

/// <summary>The provider explicitly rejected a send to an existing conversation before accepting it.</summary>
public sealed class ConversationContinuationRejectedException(Exception innerException)
    : Exception(innerException.Message, innerException);

public enum IntegrationStopOutcome
{
    NotActive,
    Unsupported,
    Attempted,
    ProviderConfirmed
}

public enum ErrorAction
{
    Throw,
    RetryIfSafe,
    RestoreConversation
}

// HTTP transport is composed rather than inherited from the browser base.
// Core constructs the outbound handler so provider calls share request observation.
public abstract class ApiIntegrationBase(
    IntegrationConnection connection, IIntegrationHost host) : IntegrationBase(connection, host)
{
    protected IntegrationHttpClient Http(Uri origin, string? messageId = null) =>
        IntegrationHost.CreateProviderHttpClient(Connection.Id, origin, messageId);
}

public abstract class LocalModelIntegrationBase(
    IntegrationConnection connection, IIntegrationHost host) : IntegrationBase(connection, host);
