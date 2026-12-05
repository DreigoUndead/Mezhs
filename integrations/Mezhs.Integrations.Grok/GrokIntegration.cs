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

    public override Task<IReadOnlyList<IntegrationModel>> GetModelsAsync(
        CancellationToken cancellationToken = default) =>
        AccountSession.UseAuthorizedAsync<IReadOnlyList<IntegrationModel>>(async (transport, accountMarker, token) =>
        {
            var catalog = await GetModelCatalogAsync(transport, accountMarker, token);
            return [new IntegrationModel("default", "Default"), ..catalog.Models
                .Where(model => !string.IsNullOrWhiteSpace(model.Id) &&
                                !string.IsNullOrWhiteSpace(model.Name) &&
                                !string.Equals(model.Id, "default", StringComparison.OrdinalIgnoreCase))
                .DistinctBy(model => model.Id, StringComparer.OrdinalIgnoreCase)];
        }, cancellationToken);

    private Task<GrokModelCatalog> GetModelCatalogAsync(
        IChatBrowserTransport transport, string? accountMarker, CancellationToken cancellationToken) =>
        GetCachedModelCatalogAsync(accountMarker, token => LoadModelCatalogAsync(transport, token),
            cancellationToken);

    private static Task<GrokModelCatalog> LoadModelCatalogAsync(
        IChatBrowserTransport transport, CancellationToken cancellationToken) =>
        transport.InvokeAsync<GrokModelCatalog>("getModels", cancellationToken: cancellationToken);

    // Native browser module selects the model within the isolated chat operation.
    protected override Task SetModelAsync(ChatContext chat, string model,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    protected override Task<PromptResult> SendCoreAsync(
        ChatContext chat, PromptRequest request,
        CancellationToken cancellationToken = default) =>
        AccountSession.UseAsync(async (transport, accountMarker, token) =>
        {
            var prompt = await BuildRestorePromptAsync(chat, request.Text, token);
            var model = request.Model?.Trim();
            GrokModelCatalog? catalog = null;
            if (!string.IsNullOrEmpty(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
                catalog = await GetCachedModelCatalogAsync(accountMarker, fetchToken =>
                    AccountSession.UseAuthorizedAsync((catalogTransport, marker, catalogToken) =>
                    {
                        if (marker != accountMarker)
                            throw new IntegrationAuthorizationRequiredException("Grok account changed while loading models.");
                        return LoadModelCatalogAsync(catalogTransport, catalogToken);
                    }, fetchToken), token);
            var response = await transport.InvokeAsync<GrokSendResponse>(
                "newChat", new GrokSendRequest(prompt, model, request.MessageId, catalog), token);
            return new PromptResult(
                response.Text, CreateMessageId(), request.Model ?? "default",
                RemoteChatUrl: response.ChatUrl);
        }, cancellationToken, chatId: chat.Id, historyMessageId: request.MessageId);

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
