using Mezhs.Browser;
using Mezhs.Browser.Electron;
using Mezhs.Configuration;
using Mezhs.Integrations;
using Mezhs.Integrations.Browser;

namespace Mezhs.Services;

public sealed class IntegrationHost(
    MezhsOptions options,
    ChatStore store) : IBrowserIntegrationHost
{
    public int BrowserIdleMinutes => options.Transport.IdleMinutes;

    public string GetConnectionRoot(string connectionId) =>
        store.GetConnectionRoot(connectionId);

    public IChatBrowserTransport CreateBrowserTransport() =>
        throw new InvalidOperationException("Provider browser history requires a connection ID.");

    public IChatBrowserTransport CreateBrowserTransport(string connectionId) =>
        new ElectronBrowserTransport(options.Transport.ElectronDirectory, CaptureFor(connectionId));

    public IntegrationHttpClient CreateProviderHttpClient(string connectionId, Uri origin, string? messageId)
    {
        if (!origin.IsAbsoluteUri || origin.Scheme is not ("http" or "https"))
            throw new ArgumentException("A provider must specify an HTTP origin.", nameof(origin));
        var handler = new ProviderHttpHistoryHandler(CaptureFor(connectionId), messageId);
        return IntegrationHttpClient.ForHttpClient(new HttpClient(handler) { BaseAddress = origin }, handler.Complete);
    }

    private BrowserHttpHistorySink CaptureFor(string connectionId)
    {
        var epoch = Guid.NewGuid().ToString("N");
        long? openedAt = null;
        var saved = false;
        void EnsureEpoch()
        {
            if (saved) return;
            openedAt ??= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            store.BeginRequestHistory(epoch, connectionId, openedAt);
            saved = true;
        }
        return new(EnsureEpoch, observation =>
        {
            EnsureEpoch();
            store.ObserveRequestHistory(epoch, connectionId, observation);
        }, sequence =>
        {
            EnsureEpoch();
            store.EndRequestHistory(epoch, sequence);
        });
    }
}
