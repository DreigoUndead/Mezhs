using System.Reflection;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.ChatGpt;

[Integration("chatgpt-web")]
public class ChatGptWebIntegration : BrowserIntegrationBase
{
    public ChatGptWebIntegration(
        IntegrationConnection connection,
        IIntegrationHost host) : base(connection, host)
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
}

public sealed class ChatGptAccountSettings : ConnectionSettings
{
    public string? Workspace { get; set; }
    public bool TemporaryChat { get; set; }
}

[Integration("chatgpt-web-account", SettingsType = typeof(ChatGptAccountSettings))]
public sealed class ChatGptAccountIntegration(IntegrationConnection connection, IIntegrationHost host)
    : HttpAccountIntegrationBase<ChatGptEndpoints>(connection, host)
{
    protected override Assembly BrowserModuleAssembly => typeof(ChatGptAccountIntegration).Assembly;
    protected override string BrowserModuleResourceName => "Mezhs.Integrations.ChatGpt.BrowserModule";
    protected override string BrowserModuleEntryFileName => "entry.js";

    public override string CreateMessageId() => Guid.NewGuid().ToString();

    public async Task<ChatGptModelCatalogProbe> ProbeTypedHttpAsync(
        Action<BrowserOperationProgress>? reportProgress = null, CancellationToken cancellationToken = default) =>
        (ChatGptModelCatalogProbe)(await RefreshModelsAsync(reportProgress, cancellationToken)).Diagnostic!;
}
