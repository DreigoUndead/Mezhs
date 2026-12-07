using System.Reflection;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.ChatGpt;

[Integration("chatgpt-web")]
public class ChatGptWebIntegration : BrowserIntegrationBase
{
    public ChatGptWebIntegration(
        IntegrationConnection connection,
        IIntegrationHost host) : base(Validate(connection), host)
    {
    }

    protected override Assembly BrowserModuleAssembly => typeof(ChatGptWebIntegration).Assembly;
    protected override string BrowserModuleResourceName => "Mezhs.Integrations.ChatGpt.BrowserModule";
    protected override string BrowserModuleEntryFileName => "entry.js";

    protected override Task<PromptResult> SendCoreAsync(
        ChatContext chat,
        PromptRequest request,
        CancellationToken cancellationToken = default) =>
        SendAnonymousAsync(chat, request, cancellationToken);

    private static IntegrationConnection Validate(IntegrationConnection connection)
    {
        if (connection.Type.Equals("chatgpt-web", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(connection.GetSetting("workspace")))
            throw new InvalidOperationException(
                $"workspace is not supported by connection '{connection.Id}'.");
        return connection;
    }
}

[Integration("chatgpt-web-account")]
public sealed class ChatGptAccountIntegration(IntegrationConnection connection, IIntegrationHost host)
    : HttpAccountIntegrationBase<ChatGptEndpoints>(connection, host), ISubmittedReplyRecovery
{
    protected override Assembly BrowserModuleAssembly => typeof(ChatGptAccountIntegration).Assembly;
    protected override string BrowserModuleResourceName => "Mezhs.Integrations.ChatGpt.BrowserModule";
    protected override string BrowserModuleEntryFileName => "entry.js";

    public override string CreateMessageId() => Guid.NewGuid().ToString();

    public Task<PromptResult?> ReadSubmittedReplyAsync(
        string chatId, string conversationId, string requestId, string? model,
        CancellationToken cancellationToken) => AccountSession.UseAsync<PromptResult?>(
        async (transport, marker, token) =>
        {
            var chat = new ChatContext(chatId, Connection.Id, conversationId,
                (_, _, _, _) => Task.FromResult<IReadOnlyList<ChatMessage>>([]));
            var turn = new ChatGptAccountProtocol(chat, new PromptRequest(requestId, "", model, []),
                isNew: false, projectId: null, workspace: null, accountMarker: marker);
            var http = new BrowserHttpExecutor(transport);
            var conversation = await http.CallAsync(turn.Conversation!, null, cancellationToken: token);
            var reply = turn.ReadReply(conversation, requireSuccessfulCompletion: true);
            return reply is null ? null : await turn.DownloadAsync(http, reply, token);
        }, cancellationToken, chatId: chatId, historyMessageId: requestId);

    public async Task<ChatGptModelCatalogProbe> ProbeTypedHttpAsync(
        Action<BrowserOperationProgress>? reportProgress = null, CancellationToken cancellationToken = default) =>
        (ChatGptModelCatalogProbe)(await RefreshModelsAsync(reportProgress, cancellationToken)).Diagnostic!;
}
