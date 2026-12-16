using System.Text.Json;
using Mezhs.Http.Direct;

namespace Mezhs.Http.Electron;

public class ElectronHttp : DirectHttp, IAsyncDisposable
{
    private readonly ElectronHttpClient _client;
    private readonly bool _ownsClient;
    private bool _sessionDisposed;

    public ElectronHttp(TimeSpan? inactivityTimeout = null)
        : this(HttpConfigLoader.Load(), inactivityTimeout)
    {
    }

    public ElectronHttp(string configPath, TimeSpan? inactivityTimeout = null)
        : this(HttpConfigLoader.Load(configPath), inactivityTimeout)
    {
    }

    public ElectronHttp(HttpClientConfig config, TimeSpan? inactivityTimeout = null)
        : this(new ElectronHttpClient(config), ownsClient: true, inactivityTimeout)
    {
    }

    public ElectronHttp(ElectronHttpClient client, bool ownsClient = false, TimeSpan? inactivityTimeout = null)
        : base((client ?? throw new ArgumentNullException(nameof(client))).Config, allocateDirectTransport: false)
    {
        _client = client;
        _ownsClient = ownsClient;
        var created = _client.CreateSessionAsync(inactivityTimeout).GetAwaiter().GetResult();
        Id = created.Id;
    }

    public Guid Id { get; }

    public SessionInfo GetInfo() => GetInfoAsync().GetAwaiter().GetResult();
    public Task<SessionInfo> GetInfoAsync(CancellationToken ct = default) =>
        _client.GetSessionAsync(Id, ct);

    public Task NavigateAsync(string url, CancellationToken ct = default) =>
        _client.NavigateAsync(Id, url, ct);

    public Task BackAsync(CancellationToken ct = default) =>
        _client.BackAsync(Id, ct);

    public Task ForwardAsync(CancellationToken ct = default) =>
        _client.ForwardAsync(Id, ct);

    public Task ReloadAsync(CancellationToken ct = default) =>
        _client.ReloadAsync(Id, ct);

    public void StopNavigation() => StopNavigationAsync().GetAwaiter().GetResult();
    public Task StopNavigationAsync(CancellationToken ct = default) =>
        _client.StopNavigationAsync(Id, ct);

    public void Show() => ShowAsync().GetAwaiter().GetResult();
    public Task ShowAsync(CancellationToken ct = default) =>
        _client.ShowAsync(Id, ct);

    public void Hide() => HideAsync().GetAwaiter().GetResult();
    public Task HideAsync(CancellationToken ct = default) =>
        _client.HideAsync(Id, ct);

    public void SetWindow(WindowRequest request) => SetWindowAsync(request).GetAwaiter().GetResult();
    public Task SetWindowAsync(WindowRequest request, CancellationToken ct = default) =>
        _client.SetWindowAsync(Id, request, ct);

    public IReadOnlyList<BrowserCookie> GetCookies(CookieFilter? filter = null) =>
        GetCookiesAsync(filter).GetAwaiter().GetResult();
    public Task<IReadOnlyList<BrowserCookie>> GetCookiesAsync(CookieFilter? filter = null, CancellationToken ct = default) =>
        _client.GetCookiesAsync(Id, filter, ct);

    public void SetCookies(IEnumerable<BrowserCookie> cookies) =>
        SetCookiesAsync(cookies).GetAwaiter().GetResult();
    public Task SetCookiesAsync(IEnumerable<BrowserCookie> cookies, CancellationToken ct = default) =>
        _client.SetCookiesAsync(Id, cookies, ct);

    public void RemoveCookie(string url, string name) =>
        RemoveCookieAsync(url, name).GetAwaiter().GetResult();
    public Task RemoveCookieAsync(string url, string name, CancellationToken ct = default) =>
        _client.RemoveCookieAsync(Id, url, name, ct);

    public Task<JsonElement?> ExecuteJavaScriptAsync(string script, CancellationToken ct = default) =>
        _client.ExecuteJavaScriptAsync(Id, script, ct);

    public Task<byte[]> ScreenshotAsync(CancellationToken ct = default) =>
        _client.ScreenshotAsync(Id, ct);

    public Task SendInputAsync(InputEvent input, CancellationToken ct = default) =>
        _client.SendInputAsync(Id, input, ct);

    public override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_sessionDisposed, this);
        ArgumentNullException.ThrowIfNull(request);

        // Resolve relative URLs against BaseAddress, snapshot correlation IDs,
        // and build origin-scoped headers, then route strictly through Electron.
        var destinationUri = ResolveDestinationUri(request);
        var (contextId, correlationId) = SnapshotCorrelationIds(request);
        var effectiveHeaders = BuildEffectiveRequestHeaders(request);

        if (request.RequestUri != destinationUri)
            request.RequestUri = destinationUri;

        return _client.SendHttpAsync(Id, request, effectiveHeaders, contextId, correlationId, ct);
    }

    protected override void Dispose(bool disposing)
    {
        if (!_sessionDisposed)
        {
            _sessionDisposed = true;
            if (disposing)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    _client.CloseSessionAsync(Id, cts.Token).GetAwaiter().GetResult();
                }
                catch
                {
                    // Repeat/best-effort disposal must remain harmless.
                }
                if (_ownsClient)
                    _client.Dispose();
            }
        }
        base.Dispose(disposing);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_sessionDisposed)
        {
            _sessionDisposed = true;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await _client.CloseSessionAsync(Id, cts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Harmless on repeat/closed session.
            }
            if (_ownsClient)
                _client.Dispose();
        }
        base.Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}
