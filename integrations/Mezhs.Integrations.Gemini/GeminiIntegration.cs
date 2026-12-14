using System.Reflection;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.Gemini;

[Integration("gemini-web")]
public sealed class GeminiWebIntegration : BrowserIntegrationBase
{
    public GeminiWebIntegration(
        IntegrationConnection connection,
        IIntegrationHost host) : base(connection, host)
    {
    }

    protected override Assembly BrowserModuleAssembly => typeof(GeminiWebIntegration).Assembly;
    protected override string BrowserModuleResourceName => "Mezhs.Integrations.Gemini.BrowserModule";

    protected override Task<PromptResult> SendCoreAsync(
        ChatContext chat,
        PromptRequest request,
        CancellationToken cancellationToken = default) =>
        SendAnonymousAsync(chat, request, cancellationToken);
}
