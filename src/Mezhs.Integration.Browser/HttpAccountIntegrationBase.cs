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
            try
            {
                await http.CallStreamAsync(send.Definition, send.Request, turn.ObserveEvent,
                    request.MessageId, Report, cancellationToken);
                streamFinished = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (BrowserAuthorizationRequiredException) { throw; }
            catch (BrowserRequestNotSubmittedException) { throw; }
            catch (BrowserStreamProtocolException) { throw; }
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
            var completed = streamFinished ? turn.CompleteStream() : null;
            if (completed is not null) result = completed;
            else
            {
                var conversation = turn.Conversation ?? throw new InvalidOperationException(
                    "Provider did not return a conversation id. The submission outcome is uncertain and must not be replayed.");
                Report(new("retrieving", "Retrieving final response."));
                var recovered = turn.PollConversation
                    ? await http.PollAsync(conversation, null, turn.ObserveConversation,
                        turn.PollIntervalMs, turn.InactivityTimeoutMs, turn.TimeoutMessage, cancellationToken)
                    : turn.ObserveConversation(await http.CallAsync(conversation, null, cancellationToken: cancellationToken)).Result;
                if (recovered is null && this is ISubmittedReplyRecovery && !newChat && chat.ProviderId is { } conversationId)
                    throw new SubmittedReplyUnavailableException(conversationId);
                result = recovered ?? throw new InvalidOperationException(SubmittedReplyUnavailableException.Description);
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
}
