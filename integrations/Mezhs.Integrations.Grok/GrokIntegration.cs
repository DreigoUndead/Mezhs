using System.Reflection;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.Grok;

/// <summary>
/// Persistent Grok account with a single session owner and per-chat isolated contexts.
/// The existing DOM provider protocol remains in place for this architecture update.
/// </summary>
[Integration("grok-web-account")]
public sealed class GrokAccountIntegration : BrowserAccountIntegrationBase
{
    public GrokAccountIntegration(
        IntegrationConnection connection, IIntegrationHost host)
        : base(Validate(connection), host) { }

    protected override Assembly BrowserModuleAssembly => typeof(GrokAccountIntegration).Assembly;
    protected override string BrowserModuleResourceName => "Mezhs.Integrations.Grok.BrowserModule";

    protected override bool SupportsModelSelection => true;
    protected override bool CanContinue(ChatContext chat) => false;
    protected override bool RestoreHistoryForNewConversation(ChatContext chat) => true;

    protected override async Task<IReadOnlyList<IntegrationModel>> DiscoverModelsAsync(
        IChatBrowserTransport transport, string? accountMarker, CancellationToken cancellationToken) =>
        (await GetCachedModelCatalogAsync(accountMarker, token => LoadModelCatalogAsync(transport, token),
            cancellationToken)).Models;

    private static Task<GrokModelCatalog> LoadModelCatalogAsync(
        IChatBrowserTransport transport, CancellationToken cancellationToken) =>
        transport.InvokeAsync<GrokModelCatalog>("getModels", cancellationToken: cancellationToken);

    protected override async Task<PromptResult> SendAccountTurnAsync(
        IChatBrowserTransport transport, ChatContext chat, PromptRequest request,
        bool newChat, string? accountMarker, CancellationToken cancellationToken)
    {
        var model = request.Model?.Trim();
        GrokModelCatalog? catalog = null;
        if (!string.IsNullOrEmpty(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
            catalog = await GetCachedModelCatalogAsync(accountMarker, fetchToken =>
                AccountSession.UseAuthorizedAsync((catalogTransport, marker, catalogToken) =>
                {
                    if (marker != accountMarker)
                        throw new IntegrationAuthorizationRequiredException("Grok account changed while loading models.");
                    return LoadModelCatalogAsync(catalogTransport, catalogToken);
                }, fetchToken), cancellationToken);
        var response = await transport.InvokeAsync<GrokSendResponse>(
            "newChat", new GrokSendRequest(request.Text, model, request.MessageId, catalog), cancellationToken);
        return new PromptResult(response.Text, CreateMessageId(), request.Model ?? "default",
            RemoteChatUrl: response.ChatUrl);
    }

    private static IntegrationConnection Validate(IntegrationConnection connection)
    {
        if (!string.IsNullOrWhiteSpace(connection.GetSetting("workspace")))
            throw new InvalidOperationException(
                $"workspace is not supported by connection '{connection.Id}'.");
        return connection;
    }

    private sealed record GrokModelCatalog(IReadOnlyList<IntegrationModel> Models, string DefaultModelId);
    private sealed record GrokSendRequest(string Prompt, string? Model, string MessageId, GrokModelCatalog? Catalog);
    private sealed record GrokSendResponse(string Text, string? ChatUrl);
}
