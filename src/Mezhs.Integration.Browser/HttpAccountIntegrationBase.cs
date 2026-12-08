using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Mezhs.Browser;

namespace Mezhs.Integrations.Browser;

public abstract class HttpAccountIntegrationBase<TEndpoints>(
    IntegrationConnection connection, IIntegrationHost host)
    : BrowserAccountIntegrationBase(connection, host)
    where TEndpoints : BrowserEndpoints, new()
{
    protected TEndpoints Endpoints { get; } = new();

    public override bool AllowFiles => Endpoints.AllowFiles;
    protected override bool SupportsModelSelection => true;
    protected override bool CanContinue(ChatContext chat) => Endpoints.CanContinue(chat);

    protected override async Task<IReadOnlyList<IntegrationModel>> DiscoverModelsAsync(
        IChatBrowserTransport transport, string? accountMarker, CancellationToken cancellationToken) =>
        (await LoadModelsAsync(transport, accountMarker, false, null, cancellationToken)).Models;

    protected Task<ModelCatalog> RefreshModelsAsync(Action<BrowserOperationProgress>? progress,
        CancellationToken cancellationToken) => AccountSession.UseAuthorizedAsync(
            (transport, marker, token) => LoadModelsAsync(transport, marker, true, progress, token),
            cancellationToken);

    private Task<ModelCatalog> LoadModelsAsync(IChatBrowserTransport transport, string? marker,
        bool refresh, Action<BrowserOperationProgress>? progress, CancellationToken token)
    {
        Task<ModelCatalog> Fetch(CancellationToken ct) => new BrowserHttpExecutor(transport)
            .CallAsync(Endpoints.BindModels(marker), null, progress, ct);
        return GetCachedModelCatalogAsync(Endpoints.CacheModels ? marker : null, Fetch, token, refresh);
    }

    protected sealed override async Task<PromptResult> SendAccountTurnAsync(
        IChatBrowserTransport transport, ChatContext chat, PromptRequest request,
        bool newChat, string? accountMarker, CancellationToken cancellationToken)
    {
        var http = new BrowserHttpExecutor(transport);
        cancellationToken.ThrowIfCancellationRequested();
        var turn = await Endpoints.CreateTurnAsync(http, Connection, chat, request, newChat, accountMarker, cancellationToken);
        void Report(BrowserOperationProgress progress) =>
            chat.ReportActivity?.Invoke(new(progress.State, progress.Detail, progress.Analysis));
        async Task Call(BrowserCall<JsonElement>? call)
        {
            if (call is not null)
                await http.CallAsync(call.Definition, call.Request, cancellationToken: cancellationToken);
        }

        var preferenceScope = (Connection.Limits?.MaxParallel ?? 1) == 1 ? accountMarker : null;
        await ApplyCachedModelPreferenceAsync(preferenceScope, turn.PreferenceKey,
            async token =>
            {
                var preference = turn.Preference ?? throw new InvalidOperationException("Missing model preference endpoint.");
                await http.CallAsync(preference.Definition, preference.Request, cancellationToken: token);
            },
            cancellationToken);
        await turn.UploadAsync(http, cancellationToken);
        await Call(turn.Initialize);
        var send = turn.Send;
        PromptResult result;
        if (send.Definition.Format is HttpResultFormat.ServerSentEvents or HttpResultFormat.Ndjson)
        {
            var streamFinished = false;
            Func<PromptResult>? recovered = null;
            try
            {
                if (turn.RecoverOpenStream && http.SupportsOperationRetirement)
                    recovered = await MonitorStreamAsync(http, turn, send, request.MessageId, Report, cancellationToken);
                else
                    await http.CallStreamAsync(send.Definition, send.Request, turn.ObserveEvent,
                        request.MessageId, Report, cancellationToken);
                streamFinished = recovered is null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (BrowserAuthorizationRequiredException) { throw; }
            catch (BrowserRequestNotSubmittedException) { throw; }
            catch (BrowserStreamProtocolException) { throw; }
            catch (BrowserOperationRetirementFailedException) { throw; }
            catch (BrowserOperationRetiredException) { throw; }
            catch (StreamRecoveryException) { throw; }
            catch (IntegrationAuthorizationRequiredException) { throw; }
            catch (IntegrationHttpException error) when (!newChat && turn.IsUnavailable(error))
            { throw new ConversationContinuationRejectedException(error); }
            catch (IntegrationHttpException) { throw; }
            catch (Exception error)
            {
                if (turn.Conversation is null)
                    throw new InvalidOperationException(
                        "Stream failed after submission; delivery may have succeeded, so the turn must not be resent.", error);
                Report(new("waiting", "Stream interrupted; reconciling existing conversation."));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var completed = recovered is not null ? recovered() : streamFinished ? turn.CompleteStream() : null;
            if (completed is not null) result = completed;
            else
            {
                var conversation = turn.Conversation ?? throw new InvalidOperationException(
                    "Provider did not return a conversation id. The submission outcome is uncertain and must not be replayed.");
                Report(new("retrieving", "Retrieving final response."));
                result = turn.PollConversation
                    ? await http.PollAsync(conversation, null, turn.ObserveConversation,
                        turn.PollIntervalMs, turn.InactivityTimeoutMs, turn.TimeoutMessage, cancellationToken)
                    : turn.ObserveConversation(await http.CallAsync(conversation, null, cancellationToken: cancellationToken)).Result
                        ?? throw new InvalidOperationException("Provider did not return a completed reply for the submitted turn.");
            }
        }
        else
        {
            try
            {
                result = await http.CallAsync(send.Definition, send.Request, Report, cancellationToken);
            }
            catch (IntegrationHttpException error) when (!newChat && turn.IsUnavailable(error))
            {
                throw new ConversationContinuationRejectedException(error);
            }
        }
        return await turn.DownloadAsync(http, result, cancellationToken);
    }

    private sealed class StreamRecoveryException(string message, Exception? inner = null)
        : InvalidOperationException(message, inner);

    // One submitted stream, at most one concurrent observation read, and one
    // completion owner. The normal stream wins if it terminates before retirement.
    private static async Task<Func<PromptResult>?> MonitorStreamAsync(
        BrowserHttpExecutor http, BrowserTurnEndpoints turn, BrowserCall<PromptResult> send,
        string messageId, Action<BrowserOperationProgress> report, CancellationToken token)
    {
        using var retireStream = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var gate = new object();
        long lastProgress = 0;
        var stream = http.CallStreamAsync(send.Definition, send.Request, data =>
        {
            lock (gate)
            {
                var before = turn.StreamProgressVersion;
                turn.ObserveEvent(data);
                if (before != turn.StreamProgressVersion)
                    lastProgress = clock.ElapsedMilliseconds;
            }
        }, messageId, report, token, retireStream.Token);

        long nextRead = turn.PollIntervalMs;
        string? lastKey = null;

        async Task<bool> RetireStreamAsync()
        {
            token.ThrowIfCancellationRequested();
            retireStream.Cancel();
            try { await stream; return false; }
            catch (BrowserOperationRetiredException) when (!token.IsCancellationRequested)
            { return true; }
        }

        try
        {
            while (!stream.IsCompleted)
            {
                token.ThrowIfCancellationRequested();
                long progress;
                long streamVersion;
                HttpEndpoint<object, JsonElement>? conversation;
                lock (gate)
                {
                    progress = lastProgress;
                    streamVersion = turn.StreamProgressVersion;
                    conversation = turn.Conversation;
                }
                var now = clock.ElapsedMilliseconds;
                if (now - progress >= turn.InactivityTimeoutMs)
                {
                    if (!await RetireStreamAsync()) return null;
                    throw new StreamRecoveryException(
                        "Provider response stopped progressing; submission outcome is uncertain and must not be replayed.");
                }

                var due = Math.Max(progress + turn.PollIntervalMs, nextRead);
                if (now < due)
                {
                    var delay = Math.Min(due - now, turn.InactivityTimeoutMs - (now - progress));
                    await Task.WhenAny(stream, Task.Delay(TimeSpan.FromMilliseconds(delay), token));
                    continue;
                }

                nextRead = now + turn.PollIntervalMs;
                if (conversation is null) continue;

                // Independent read deadline; never use the stream's user-cancel
                // path to retire a conversation observation.
                using var retireRead = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var read = http.CallAsync(conversation, null, cancellationToken: token,
                    retirementToken: retireRead.Token);
                if (await Task.WhenAny(stream, read) == stream)
                {
                    retireRead.Cancel();
                    try { await read; }
                    catch (BrowserOperationRetiredException) when (!token.IsCancellationRequested) { }
                    catch (IntegrationHttpException) when (!token.IsCancellationRequested) { }
                    catch (BrowserAuthorizationRequiredException) when (!token.IsCancellationRequested) { }
                    await stream;
                    return null;
                }

                JsonElement value;
                try { value = await read; }
                catch (BrowserOperationRetiredException) when (!token.IsCancellationRequested)
                { continue; }
                catch (IntegrationHttpException error) when (error.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    nextRead = clock.ElapsedMilliseconds + Math.Max((long)turn.PollIntervalMs, error.RetryAfterMs ?? 0);
                    continue;
                }
                catch (IntegrationHttpException error) when ((int?)error.StatusCode >= 500 ||
                    error.StatusCode == HttpStatusCode.NotFound)
                { continue; }

                if (stream.IsCompleted) break;
                Func<PromptResult>? select;
                lock (gate)
                {
                    // New stream evidence arrived during the read: prefer it.
                    if (turn.StreamProgressVersion != streamVersion) continue;
                    var observation = turn.ObserveConversation(value, openStream: true);
                    if (observation.ProgressKey is { } key && key != lastKey)
                    {
                        lastKey = key;
                        lastProgress = clock.ElapsedMilliseconds;
                    }
                    select = observation.Select;
                }
                if (select is null) continue;

                report(new("retrieving", "Completed reply found while stream remained open; retiring local stream."));
                if (await RetireStreamAsync()) return select;
                return null;
            }
            await stream;
            return null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Observe the stream's existing scoped user-cancel cleanup.
            try { await stream; } catch (Exception) { }
            throw;
        }
        catch (BrowserOperationRetirementFailedException)
        {
            if (!stream.IsCompleted)
                await RetireStreamAsync();
            throw;
        }
        catch (Exception error) when (!stream.IsCompleted)
        {
            // A recovery-read failure must not leave the stream operation alive,
            // or fall through to the less strict closed-stream reconciliation.
            if (!await RetireStreamAsync()) return null;
            throw new StreamRecoveryException("Open-stream recovery failed; submission must not be replayed.", error);
        }
    }
}
