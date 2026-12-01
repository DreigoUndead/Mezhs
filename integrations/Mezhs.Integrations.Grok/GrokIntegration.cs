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
        await transport.InvokeAsync<IntegrationModel[]>("getModels", cancellationToken: cancellationToken);

    protected override async Task<PromptResult?> SendAccountTurnAsync(
        IChatBrowserTransport transport, ChatContext chat, PromptRequest request,
        bool newChat, CancellationToken cancellationToken)
    {
        var response = await transport.InvokeAsync<GrokSendResponse>(
            "newChat", new GrokSendRequest(request.Text, request.Model, request.MessageId), cancellationToken);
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

    private sealed record GrokSendRequest(string Prompt, string? Model, string MessageId);
    private sealed record GrokSendResponse(string Text, string? ChatUrl);
}
