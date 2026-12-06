using Mezhs.Browser;
using Mezhs.Browser.Electron;
using Mezhs.Configuration;
using Mezhs.Integrations.Browser;

namespace Mezhs.Services;

public sealed class IntegrationHost(
    int browserIdleMinutes,
    string electronDirectory,
    ChatStore store) : IBrowserIntegrationHost
{
    public int BrowserIdleMinutes => browserIdleMinutes;

    public string GetConnectionRoot(string connectionId) =>
        store.GetConnectionRoot(connectionId);

    public IChatBrowserTransport CreateBrowserTransport() =>
        new ElectronBrowserTransport(electronDirectory);
}
