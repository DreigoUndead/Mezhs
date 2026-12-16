using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mezhs.Http.Direct;

namespace Mezhs.Http.Electron;

public sealed class ElectronHttpClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly bool _ownsManager;
    private bool _disposed;

    public ElectronHttpClient()
        : this(HttpConfigLoader.Load())
    {
    }

    public ElectronHttpClient(string configPath)
        : this(HttpConfigLoader.Load(configPath))
    {
    }

    public ElectronHttpClient(HttpClientConfig config)
        : this(config, new ElectronServiceManager(config), ownsManager: true)
    {
    }

    public ElectronHttpClient(HttpClientConfig config, ElectronServiceManager serviceManager, bool ownsManager = false)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        ServiceManager = serviceManager ?? throw new ArgumentNullException(nameof(serviceManager));
        _ownsManager = ownsManager;
        _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public HttpClientConfig Config { get; }
    public ElectronServiceManager ServiceManager { get; }

    public Task<bool> IsServiceRunningAsync(CancellationToken ct = default) =>
        TryPingAsync(ct);

    public async Task<SessionInfo> CreateSessionAsync(TimeSpan? inactivityTimeout = null, CancellationToken ct = default)
    {
        if (inactivityTimeout is { } t && t <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(inactivityTimeout), "Inactivity timeout must be positive.");

        var payload = inactivityTimeout is { } timeout
            ? new { inactivityTimeoutSeconds = timeout.TotalSeconds }
            : (object)new { };

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var endpoint = await ServiceManager.EnsureStartedAsync(forceRestartIfUnhealthy: attempt > 0, ct).ConfigureAwait(false);
            try
            {
                using var req = BuildRequest(endpoint, HttpMethod.Post, "/sessions");
                req.Content = JsonContent.Create(payload, options: JsonOptions);
                using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (res.StatusCode == HttpStatusCode.ServiceUnavailable && attempt == 0)
                    continue;

                await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
                var wire = await res.Content.ReadFromJsonAsync<SessionInfoWire>(JsonOptions, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Empty session create response.");
                return wire.ToPublic();
            }
            catch (HttpRequestException) when (attempt == 0)
            {
                // Last-session-close race: service exited just before POST /sessions reached it.
            }
        }

        throw new InvalidOperationException("Failed to create ElectronHttp session after service startup retry.");
    }

    public async Task<IReadOnlyList<SessionInfo>> ListSessionsAsync(CancellationToken ct = default)
    {
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Get, "/sessions");
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        var list = await res.Content.ReadFromJsonAsync<SessionInfoWire[]>(JsonOptions, ct).ConfigureAwait(false) ?? [];
        return list.Select(x => x.ToPublic()).ToArray();
    }

    public async Task<SessionInfo> GetSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Get, $"/sessions/{sessionId:D}");
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        var wire = await res.Content.ReadFromJsonAsync<SessionInfoWire>(JsonOptions, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Empty session info response.");
        return wire.ToPublic();
    }

    public async Task CloseSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        ElectronServiceManager.ServiceEndpoint endpoint;
        try
        {
            endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Service already exited (no sessions remain).
            return;
        }

        try
        {
            using var req = BuildRequest(endpoint, HttpMethod.Delete, $"/sessions/{sessionId:D}");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (res.StatusCode == HttpStatusCode.NoContent || res.StatusCode == HttpStatusCode.NotFound)
                return;
            await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Service may have exited after closing the final session.
        }
    }

    public async Task<SessionInfo> NavigateAsync(Guid sessionId, string url, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        return await PostSessionActionAsync<SessionInfoWire>(sessionId, "navigate", new { url }, ct)
            .ContinueWith(t => t.GetAwaiter().GetResult().ToPublic(), TaskScheduler.Default).ConfigureAwait(false);
    }

    public async Task<SessionInfo> BackAsync(Guid sessionId, CancellationToken ct = default) =>
        (await PostSessionActionAsync<SessionInfoWire>(sessionId, "back", null, ct).ConfigureAwait(false)).ToPublic();

    public async Task<SessionInfo> ForwardAsync(Guid sessionId, CancellationToken ct = default) =>
        (await PostSessionActionAsync<SessionInfoWire>(sessionId, "forward", null, ct).ConfigureAwait(false)).ToPublic();

    public async Task<SessionInfo> ReloadAsync(Guid sessionId, CancellationToken ct = default) =>
        (await PostSessionActionAsync<SessionInfoWire>(sessionId, "reload", null, ct).ConfigureAwait(false)).ToPublic();

    public async Task<SessionInfo> StopNavigationAsync(Guid sessionId, CancellationToken ct = default) =>
        (await PostSessionActionAsync<SessionInfoWire>(sessionId, "stop", null, ct).ConfigureAwait(false)).ToPublic();

    public async Task<SessionInfo> ShowAsync(Guid sessionId, CancellationToken ct = default) =>
        (await PostSessionActionAsync<SessionInfoWire>(sessionId, "show", null, ct).ConfigureAwait(false)).ToPublic();

    public async Task<SessionInfo> HideAsync(Guid sessionId, CancellationToken ct = default) =>
        (await PostSessionActionAsync<SessionInfoWire>(sessionId, "hide", null, ct).ConfigureAwait(false)).ToPublic();

    public async Task<SessionInfo> SetWindowAsync(Guid sessionId, WindowRequest window, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(window);
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Patch, $"/sessions/{sessionId:D}/window");
        req.Content = JsonContent.Create(window, options: JsonOptions);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        var wire = await res.Content.ReadFromJsonAsync<SessionInfoWire>(JsonOptions, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Empty window update response.");
        return wire.ToPublic();
    }

    public async Task<IReadOnlyList<BrowserCookie>> GetCookiesAsync(
        Guid sessionId,
        CookieFilter? filter = null,
        CancellationToken ct = default)
    {
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(filter?.Url)) qs.Add($"url={Uri.EscapeDataString(filter.Url)}");
        if (!string.IsNullOrWhiteSpace(filter?.Name)) qs.Add($"name={Uri.EscapeDataString(filter.Name)}");
        if (!string.IsNullOrWhiteSpace(filter?.Domain)) qs.Add($"domain={Uri.EscapeDataString(filter.Domain)}");
        var path = $"/sessions/{sessionId:D}/cookies" + (qs.Count > 0 ? "?" + string.Join("&", qs) : "");

        using var req = BuildRequest(endpoint, HttpMethod.Get, path);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        return await res.Content.ReadFromJsonAsync<BrowserCookie[]>(JsonOptions, ct).ConfigureAwait(false) ?? [];
    }

    public async Task SetCookiesAsync(
        Guid sessionId,
        IEnumerable<BrowserCookie> cookies,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cookies);
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Put, $"/sessions/{sessionId:D}/cookies");
        req.Content = JsonContent.Create(new { cookies = cookies.ToArray() }, options: JsonOptions);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
    }

    public async Task RemoveCookieAsync(
        Guid sessionId,
        string url,
        string name,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        var path = $"/sessions/{sessionId:D}/cookies?url={Uri.EscapeDataString(url)}&name={Uri.EscapeDataString(name)}";
        using var req = BuildRequest(endpoint, HttpMethod.Delete, path);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
    }

    public async Task<JsonElement?> ExecuteJavaScriptAsync(
        Guid sessionId,
        string script,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        var payload = await PostSessionActionAsync<ExecuteResponseWire>(sessionId, "execute", new { script }, ct)
            .ConfigureAwait(false);
        return payload.Result;
    }

    public async Task SendInputAsync(Guid sessionId, InputEvent input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Post, $"/sessions/{sessionId:D}/input");
        req.Content = JsonContent.Create(input, options: JsonOptions);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
    }

    public async Task<byte[]> ScreenshotAsync(Guid sessionId, CancellationToken ct = default)
    {
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Get, $"/sessions/{sessionId:D}/screenshot");
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        return await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    public async Task<HttpResponseMessage> SendHttpAsync(
        Guid sessionId,
        HttpRequestMessage request,
        IReadOnlyDictionary<string, string[]> effectiveHeaders,
        Guid? contextId,
        Guid? correlationId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(effectiveHeaders);

        var targetUri = request.RequestUri ?? throw new InvalidOperationException("RequestUri is required.");
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);

        var headerMap = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in effectiveHeaders)
            headerMap[pair.Key] = pair.Value;

        var meta = new RemoteHttpRequest(
            Url: targetUri.ToString(),
            Method: request.Method.Method,
            Headers: headerMap,
            ContextId: contextId,
            CorrelationId: correlationId);

        var encodedMeta = Base64UrlEncodeUtf8(JsonSerializer.Serialize(meta, JsonOptions));
        if (Encoding.UTF8.GetByteCount(encodedMeta) > Config.MaxHeaderMetadataBytes)
            throw new InvalidOperationException("Request metadata header exceeds configured MaxHeaderMetadataBytes.");

        var outerRequest = BuildRequest(endpoint, HttpMethod.Post, $"/sessions/{sessionId:D}/http");
        outerRequest.Headers.TryAddWithoutValidation("X-ElectronHttp-Request", encodedMeta);

        if (request.Content is not null)
        {
            var stream = await request.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var streamContent = new StreamContent(stream);
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            if (request.Content.Headers.ContentLength is { } contentLength)
                streamContent.Headers.ContentLength = contentLength;
            outerRequest.Content = streamContent;
        }
        else
        {
            outerRequest.Content = new ByteArrayContent([]);
            outerRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        HttpResponseMessage outerResponse;
        try
        {
            outerResponse = await _http.SendAsync(outerRequest, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        finally
        {
            outerRequest.Dispose();
        }

        if (outerResponse.StatusCode != HttpStatusCode.OK)
        {
            try
            {
                await EnsureSuccessAsync(outerResponse, ct).ConfigureAwait(false);
            }
            finally
            {
                outerResponse.Dispose();
            }
            throw new InvalidOperationException("Unexpected non-200 status from ElectronHttp service.");
        }

        if (!outerResponse.Headers.TryGetValues("X-ElectronHttp-Response", out var metaValues))
        {
            outerResponse.Dispose();
            throw new InvalidOperationException("ElectronHttp service response omitted X-ElectronHttp-Response metadata.");
        }

        RemoteHttpResponse remoteMeta;
        try
        {
            var rawMeta = metaValues.First();
            var decodedJson = Base64UrlDecodeUtf8(rawMeta);
            remoteMeta = JsonSerializer.Deserialize<RemoteHttpResponse>(decodedJson, JsonOptions)
                ?? throw new InvalidOperationException("Empty RemoteHttpResponse metadata.");
        }
        catch
        {
            outerResponse.Dispose();
            throw;
        }

        var responseStream = await outerResponse.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var wrappedStream = new OuterResponseOwningStream(responseStream, outerResponse);
        var destinationResponse = new HttpResponseMessage((HttpStatusCode)remoteMeta.StatusCode)
        {
            RequestMessage = request,
            Content = new StreamContent(wrappedStream)
        };

        foreach (var (name, values) in remoteMeta.Headers)
        {
            if (!destinationResponse.Headers.TryAddWithoutValidation(name, values))
                destinationResponse.Content.Headers.TryAddWithoutValidation(name, values);
        }

        return destinationResponse;
    }

    private async Task<T> PostSessionActionAsync<T>(
        Guid sessionId,
        string action,
        object? payload,
        CancellationToken ct)
    {
        var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
        using var req = BuildRequest(endpoint, HttpMethod.Post, $"/sessions/{sessionId:D}/{action}");
        req.Content = JsonContent.Create(payload ?? new { }, options: JsonOptions);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(res, ct).ConfigureAwait(false);
        return await res.Content.ReadFromJsonAsync<T>(JsonOptions, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Empty response from /{action}.");
    }

    private async Task<bool> TryPingAsync(CancellationToken ct)
    {
        try
        {
            var endpoint = await ServiceManager.GetRunningEndpointAsync(ct).ConfigureAwait(false);
            using var req = BuildRequest(endpoint, HttpMethod.Get, "/health");
            using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
            return res.StatusCode == HttpStatusCode.OK;
        }
        catch
        {
            return false;
        }
    }

    private static HttpRequestMessage BuildRequest(
        ElectronServiceManager.ServiceEndpoint endpoint,
        HttpMethod method,
        string relativePath)
    {
        var req = new HttpRequestMessage(method, new Uri(endpoint.BaseUri, relativePath));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Token);
        return req;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        ErrorEnvelope? envelope = null;
        string? rawBody = null;
        try
        {
            rawBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(rawBody))
                envelope = JsonSerializer.Deserialize<ErrorEnvelope>(rawBody, JsonOptions);
        }
        catch
        {
            // Fall back to status phrase.
        }

        var code = envelope?.Code ?? "http_error";
        var message = envelope?.Message ?? (string.IsNullOrWhiteSpace(rawBody)
            ? $"ElectronHttp service returned {(int)response.StatusCode} ({response.ReasonPhrase})."
            : rawBody);
        throw new ElectronServiceException(response.StatusCode, code, message);
    }

    private static string Base64UrlEncodeUtf8(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string Base64UrlDecodeUtf8(string encoded)
    {
        var padded = encoded.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _http.Dispose();
        if (_ownsManager)
            ServiceManager.Dispose();
    }

    private sealed record ExecuteResponseWire(JsonElement? Result);
    private sealed record ErrorEnvelope(string? Code, string? Message);

    private sealed class OuterResponseOwningStream(Stream inner, HttpResponseMessage owner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { inner.Dispose(); }
                finally { owner.Dispose(); }
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            try { await inner.DisposeAsync().ConfigureAwait(false); }
            finally { owner.Dispose(); }
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
