using Mezhs.Browser;

namespace Mezhs.Integrations.Browser;

// Account-specific virtual operations share the existing BrowserAccountSession.
// BrowserIntegrationBase retains ownership of transport lifecycle and send limits.
public abstract class BrowserAccountIntegrationBase(
    IntegrationConnection connection, IIntegrationHost host)
    : BrowserIntegrationBase(connection, host), IConversationContextOwner
{
    protected BrowserAccountSession AccountSession => CreateAccountSession();

    public sealed override async Task<IReadOnlyList<IntegrationModel>> GetModelsAsync(
        CancellationToken cancellationToken = default) =>
        IntegrationModel.Selectable(await AccountSession.UseAuthorizedAsync<IReadOnlyList<IntegrationModel>>(
            DiscoverModelsAsync, cancellationToken));

    protected abstract Task<IReadOnlyList<IntegrationModel>> DiscoverModelsAsync(
        IChatBrowserTransport transport, string? accountMarker, CancellationToken cancellationToken);

    protected virtual bool CanContinue(ChatContext chat) =>
        !string.IsNullOrWhiteSpace(chat.ProviderId);

    protected virtual bool RestoreHistoryForNewConversation(ChatContext chat) =>
        chat.RestoreConversation;

    protected sealed override Task<PromptResult> SendCoreAsync(
        ChatContext chat, PromptRequest request, CancellationToken cancellationToken) =>
        AccountSession.UseAsync(async (transport, accountMarker, token) =>
        {
            var newChat = !CanContinue(chat);
            var restored = newChat && RestoreHistoryForNewConversation(chat)
                ? request with { Text = await BuildRestorePromptAsync(chat, request.Text, token) }
                : request;
            return await SendAccountTurnAsync(transport, chat, restored, newChat, accountMarker, token);
        }, cancellationToken,
        stage => chat.ReportActivity?.Invoke(new IntegrationActivity("preparing", stage)),
        chatId: chat.Id, historyMessageId: request.MessageId);

    protected abstract Task<PromptResult> SendAccountTurnAsync(
        IChatBrowserTransport transport, ChatContext chat, PromptRequest request,
        bool newChat, string? accountMarker, CancellationToken cancellationToken);

    public override Task LoginAsync(CancellationToken cancellationToken = default) =>
        AccountSession.LoginAsync(cancellationToken);

    public override Task OpenBrowserAsync(CancellationToken cancellationToken = default) =>
        AccountSession.OpenBrowserAsync(cancellationToken);

    public override Task<System.Text.Json.JsonElement> DiagnoseAsync(
        string operation,
        System.Text.Json.JsonElement arguments,
        CancellationToken cancellationToken = default) =>
        BrowserDiagnostics.InvokeAsync(AccountSession, operation, arguments, cancellationToken);

    public Task RetainConversationAsync(string chatId) =>
        AccountSession.RetainConversationAsync(chatId);

    public Task ReleaseConversationAsync(string chatId) =>
        AccountSession.ReleaseConversationAsync(chatId);
}
