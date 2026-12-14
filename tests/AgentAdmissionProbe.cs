using System.Reflection;
using Mezhs.Integrations;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.AdmissionProbe;

// Test-only provider. It uses the actual BrowserIntegrationBase admission gates,
// but does not create Electron transports or access a real account.
public sealed class ProbeSettings : ConnectionSettings
{
    public string? Workspace { get; set; }
}

[Integration("admission-probe", SettingsType = typeof(ProbeSettings))]
public sealed class ProbeIntegration(IntegrationConnection connection, IIntegrationHost host)
    : BrowserIntegrationBase(connection, host)
{
    protected override Assembly BrowserModuleAssembly => typeof(ProbeIntegration).Assembly;
    protected override string BrowserModuleResourceName => "not-used";

    protected override async Task<PromptResult> SendCoreAsync(
        ChatContext chat, PromptRequest request, CancellationToken cancellationToken)
    {
        var workspace = ((ProbeSettings)Connection.Settings).Workspace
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
