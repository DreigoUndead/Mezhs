using System.Reflection;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.Gemini;

[Integration("gemini-web-account")]
public sealed class GeminiAccountIntegration(IntegrationConnection connection, IIntegrationHost host)
    : BrowserAccountIntegrationBase(Validate(connection), host)
{
    protected override Assembly BrowserModuleAssembly => typeof(GeminiAccountIntegration).Assembly;
    protected override string BrowserModuleResourceName => "Mezhs.Integrations.Gemini.BrowserModule";
    protected override bool RestoreHistoryForNewConversation(ChatContext chat) => false;

    protected override Task<IReadOnlyList<IntegrationModel>> DiscoverModelsAsync(
        IChatBrowserTransport transport, string? accountMarker, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IntegrationModel>>([]);

    protected override async Task<PromptResult> SendAccountTurnAsync(
        IChatBrowserTransport transport, ChatContext chat, PromptRequest request,
        bool newChat, string? accountMarker, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accountMarker))
            throw new IntegrationAuthorizationRequiredException("Gemini account identity is unavailable.");
        if (newChat && (chat.RestoreConversation || !string.IsNullOrWhiteSpace(chat.RemoteChatUrl) ||
            !string.IsNullOrWhiteSpace(chat.RemoteParentMessageId) ||
            (await chat.GetHistoryAsync(limit: 1, cancellationToken: cancellationToken)).Count != 0))
            throw new InvalidOperationException("Gemini cannot safely restore history without verified account ownership.");

        var response = await transport.InvokeAsync<AccountTurnResponse>("sendAccountTurn",
            new { prompt = request.Text, request.MessageId, chatId = chat.Id, chat.ProviderId,
                chat.RemoteChatUrl, accountMarker, newChat }, cancellationToken);
        if (string.IsNullOrWhiteSpace(response.Text) || response.Text.Length > 1_000_000 ||
            string.IsNullOrWhiteSpace(response.ProviderId) ||
            !Uri.TryCreate(response.ChatUrl, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || url.Host != "gemini.google.com" ||
            !url.IsDefaultPort || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0 ||
            response.ProviderId.Length != 16 || !response.ProviderId.All(Uri.IsHexDigit) ||
            url.AbsolutePath != "/app/" + response.ProviderId)
            throw new InvalidOperationException("Gemini returned an invalid turn result; submission outcome is uncertain.");
        if (!newChat && !string.Equals(chat.ProviderId, response.ProviderId, StringComparison.Ordinal))
            throw new InvalidOperationException("Gemini returned a different conversation; submission outcome is uncertain.");
        return new PromptResult(response.Text, CreateMessageId(), "default",
            ProviderId: response.ProviderId, RemoteChatUrl: response.ChatUrl);
    }

    private static IntegrationConnection Validate(IntegrationConnection connection)
    {
        if (!string.IsNullOrWhiteSpace(connection.GetSetting("workspace")))
            throw new InvalidOperationException("Gemini account does not support workspace settings.");
        return connection;
    }

    private sealed record AccountTurnResponse(string Text, string ProviderId, string ChatUrl);
}
