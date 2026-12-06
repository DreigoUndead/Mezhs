using System.Threading.Channels;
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
        var channel = Channel.CreateBounded<BrowserHttpObservation>(new BoundedChannelOptions(2048)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });
        var gate = new object();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? writer = null;
        long? finalSequence = null;
        var ending = false;
        long openedAt = 0;

        Task StartWriter()
        {
            if (writer is not null) return writer;
            openedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            // Record the start outside SQLite so another host's write lock cannot
            // hide an epoch when this process exits before the writer gets a lock.
            ReportHistory(() => store.StageRequestHistoryStart(epoch, connectionId, openedAt));
            return writer = Task.Run(PersistAsync);
        }

        Task Begin()
        {
            lock (gate) _ = StartWriter();
            return started.Task;
        }

        async Task PersistAsync()
        {
            var saved = false;
            void EnsureEpoch()
            {
                if (saved) return;
                store.BeginRequestHistory(epoch, connectionId, openedAt);
                saved = true;
            }
            ReportHistory(EnsureEpoch);
            started.TrySetResult();
            await foreach (var observation in channel.Reader.ReadAllAsync())
                ReportHistory(() =>
                {
                    EnsureEpoch();
                    store.ObserveRequestHistory(epoch, connectionId, observation);
                });
            ReportHistory(() =>
            {
                EnsureEpoch();
                store.EndRequestHistory(epoch, finalSequence);
            });
        }

        return new(Begin, observation =>
        {
            _ = Begin();
            // Sequence numbers make saturation visible without delaying provider traffic.
            channel.Writer.TryWrite(observation);
        }, sequence =>
        {
            lock (gate)
            {
                var completion = StartWriter();
                if (!ending)
                {
                    ending = true;
                    finalSequence = sequence;
                    channel.Writer.TryComplete();
                }
                return completion;
            }
        });
    }

    private static void ReportHistory(Action action)
    {
        try { action(); }
        catch (Exception ex) { Console.Error.WriteLine($"Provider request history write failed ({ex.GetType().Name})."); }
    }
}
