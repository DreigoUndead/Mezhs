using System.Text.Json;
using Mezhs.Browser;

namespace Mezhs.Integrations.Browser;

public abstract class HttpAccountIntegrationBase<TEndpoints>(
    IntegrationConnection connection, IIntegrationHost host)
    : BrowserAccountIntegrationBase(connection, host)
    where TEndpoints : BrowserEndpoints, new()
{
    protected TEndpoints Endpoints { get; } = new();
    private readonly object _modelsGate = new();
    private (string Marker, Task<ModelCatalog> Load)? _models;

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
        if (!Endpoints.CacheModels || marker is null) return Fetch(token);
        lock (_modelsGate)
        {
            if (_models is not { } cached || cached.Marker != marker ||
                cached.Load.IsFaulted || cached.Load.IsCanceled || (refresh && cached.Load.IsCompleted))
                _models = (marker, Fetch(CancellationToken.None));
            return _models.Value.Load.WaitAsync(token);
        }
    }

    protected sealed override async Task<PromptResult?> SendAccountTurnAsync(
        IChatBrowserTransport transport, ChatContext chat, PromptRequest request,
        bool newChat, CancellationToken cancellationToken)
    {
        var http = new BrowserHttpExecutor(transport);
        cancellationToken.ThrowIfCancellationRequested();
        var turn = await Endpoints.CreateTurnAsync(http, Connection, chat, request, newChat, cancellationToken);
        void Report(BrowserOperationProgress progress) =>
            chat.ReportActivity?.Invoke(new(progress.State, progress.Detail, progress.Analysis));
        async Task Call(BrowserCall<JsonElement>? call)
        {
            if (call is not null)
                await http.CallAsync(call.Definition, call.Request, cancellationToken: cancellationToken);
        }

        await Call(turn.Preference);
        if (!newChat && turn.CheckConversation is { } check)
        {
            try { await http.CallAsync(check, null, cancellationToken: cancellationToken); }
            catch (IntegrationHttpException error) when (turn.IsUnavailable(error)) { return null; }
        }
        await turn.UploadAsync(http, cancellationToken);
        await Call(turn.Initialize);
        var send = turn.Send;
        PromptResult result;
        if (send.Definition.Format is HttpResultFormat.ServerSentEvents or HttpResultFormat.Ndjson)
        {
            try
            {
                await http.CallStreamAsync(send.Definition, send.Request, turn.ObserveEvent,
                    request.MessageId, Report, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (BrowserAuthorizationRequiredException) { throw; }
            catch (BrowserRequestNotSubmittedException) { throw; }
            catch (BrowserStreamProtocolException) { throw; }
            catch (IntegrationAuthorizationRequiredException) { throw; }
            catch (IntegrationHttpException) { throw; }
            catch (Exception error)
            {
                if (turn.Conversation is null)
                    throw new InvalidOperationException(
                        "Stream failed after submission; delivery may have succeeded, so the turn must not be resent.", error);
                Report(new("waiting", "Stream interrupted; reconciling existing conversation."));
            }

            var conversation = turn.Conversation ?? throw new InvalidOperationException(
                "Provider did not return a conversation id. The submission outcome is uncertain and must not be replayed.");
            Report(new("retrieving", "Retrieving final response."));
            result = await http.PollAsync(conversation, null, turn.ObserveConversation,
                turn.PollIntervalMs, turn.InactivityTimeoutMs, turn.TimeoutMessage, cancellationToken);
        }
        else
        {
            result = await http.CallAsync(send.Definition, send.Request, Report, cancellationToken);
        }
        return await turn.DownloadAsync(http, result, cancellationToken);
    }
}
