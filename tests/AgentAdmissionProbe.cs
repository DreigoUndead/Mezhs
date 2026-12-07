using System.Reflection;
using Mezhs.Integrations;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.AdmissionProbe;

// Test-only provider. It uses the actual BrowserIntegrationBase admission gates,
// but does not create Electron transports or access a real account.
[Integration("admission-probe")]
public sealed class ProbeIntegration(IntegrationConnection connection, IIntegrationHost host)
    : BrowserIntegrationBase(connection, host)
{
    protected override Assembly BrowserModuleAssembly => typeof(ProbeIntegration).Assembly;
    protected override string BrowserModuleResourceName => "not-used";

    protected override async Task<PromptResult> SendCoreAsync(
        ChatContext chat, PromptRequest request, CancellationToken cancellationToken)
    {
        var workspace = Connection.GetSetting("workspace")
            ?? throw new InvalidOperationException("Probe workspace missing.");
        var prefix = Path.Combine(workspace, Connection.Id + "-" + request.MessageId);
        File.WriteAllText(prefix + ".started", "started");
        chat.ReportActivity?.Invoke(new IntegrationActivity("waiting", "Provider-side processing"));
        while (!File.Exists(prefix + ".release") && !File.Exists(prefix + ".fail"))
            await Task.Delay(25, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(prefix + ".fail"))
            throw new InvalidOperationException("Deterministic probe provider failure.");
        File.WriteAllText(prefix + ".finished", "finished");
        return new PromptResult("Probe response completed.", CreateMessageId(), "default");
    }
}

[Integration("model-retry-probe")]
public sealed class ModelRetryProbe(IntegrationConnection connection, IIntegrationHost host)
    : IntegrationBase(connection, host), ISubmittedReplyRecovery, IConversationContextOwner
{
    public override bool AllowFiles => true;

    public override Task<PromptResult> PromptAsync(
        ChatContext chat, PromptRequest request, CancellationToken cancellationToken = default)
    {
        var prefix = Prefix(chat.Id);
        File.AppendAllLines(prefix + ".submissions", [request.MessageId]);
        if (chat.ProviderId is null)
        {
            File.WriteAllText(prefix + ".input", "attachment bytes");
            if (request.Text.Contains("legacy retry fixture", StringComparison.Ordinal))
                File.WriteAllText(prefix + ".legacy", "");
            var replyId = CreateMessageId();
            return Task.FromResult(new PromptResult(
                $"<SH>echo ran >> \"{prefix}.shell\"</SH>\n<ATTACH>{prefix}.input</ATTACH>",
                replyId, "default", chat.Id, RemoteParentMessageId: replyId));
        }

        File.WriteAllLines(prefix + ".input-ids", request.Files.Select(file => file.FileId));
        if (File.Exists(prefix + ".legacy"))
            throw new InvalidOperationException(SubmittedReplyUnavailableException.Description);
        File.WriteAllText(prefix + ".hold-cleanup", "");
        throw new SubmittedReplyUnavailableException(chat.ProviderId);
    }

    public async Task<PromptResult?> ReadSubmittedReplyAsync(
        string chatId, string conversationId, string requestId, string? model,
        CancellationToken cancellationToken)
    {
        var prefix = Prefix(chatId);
        if (conversationId != chatId || File.ReadAllLines(prefix + ".submissions").Last() != requestId)
            throw new InvalidOperationException("The retry attempted to read the wrong provider turn.");
        File.AppendAllLines(prefix + ".reads", [requestId]);
        while (!File.Exists(prefix + ".ready") && !File.Exists(prefix + ".unavailable"))
            await Task.Delay(25, cancellationToken);
        if (File.Exists(prefix + ".unavailable"))
        {
            File.Delete(prefix + ".unavailable");
            return null;
        }
        File.WriteAllText(prefix + ".output", "recovered output");
        var replyId = requestId + "-reply";
        return new PromptResult("Recovered model reply.\n<DONE>", replyId, model ?? "default", conversationId,
            [new IntegrationOutputFile(prefix + ".output", "recovered.txt", "text/plain")],
            RemoteParentMessageId: replyId);
    }

    private string Prefix(string chatId) => Path.Combine(Connection.GetSetting("workspace")!, "retry-" + chatId);

    public Task RetainConversationAsync(string chatId) => Task.CompletedTask;

    public override Task<IntegrationStopOutcome> StopAsync(
        string chatId, string messageId, CancellationToken cancellationToken = default)
    {
        File.AppendAllLines(Prefix(chatId) + ".stops", [messageId]);
        return Task.FromResult(IntegrationStopOutcome.Attempted);
    }

    public async Task ReleaseConversationAsync(string chatId)
    {
        var prefix = Prefix(chatId);
        if (!File.Exists(prefix + ".hold-cleanup"))
            return;

        File.WriteAllText(prefix + ".cleanup", "");
        while (!File.Exists(prefix + ".release-cleanup"))
            await Task.Delay(25);
    }
}
