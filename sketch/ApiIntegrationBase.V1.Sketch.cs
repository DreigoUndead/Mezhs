// V1 — synchronous API integration boundary, derived from BrowserBase V4,
// ChatGPT Account V13 and ChatGPT OAuth V1. Uncompiled architecture sketch.
// IntegrationBase supplies Connection, Conversation, Turn, IsAlive and StopToken.
// StopToken is cancelled on Stop/terminal disposal; no worker thread lives here.
// One operation at a time per instance. The caller/runtime owns admission and lifetime.
// DirectHttp owns HTTP logging; ContextId = conversation PK, CorrelationId = active turn PK.
// REQUIRED transport change: MetadataOnlyOptionKey suppresses capture of URLs' query
// strings, headers, request/response bodies and error text for sensitive requests,
// including failures/truncated bodies. Log method, sanitized destination, IDs, status, sizes, timing.
// Both DirectHttp and ElectronHttp must honor the option. Redirects must not carry
// provider-scoped credentials or credential-bearing bodies to another origin.
// This sketch intentionally references the new transport option so it cannot be
// compiled against the old logging behavior by accident.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Mezhs.Http.Direct;

namespace Mezhs.Integrations;

public abstract class ApiIntegrationBase(IntegrationConnection connection, EndpointCollection endpoints)
    : IntegrationBase(connection)
{
    protected EndpointCollection Endpoints { get; } = endpoints;
    protected virtual IReadOnlyDictionary<string, string> RequestHeaders { get; set; } =
        new Dictionary<string, string>();

    private DirectHttp? _http;
    protected DirectHttp Http => _http ?? OpenHttp();
    protected virtual DirectHttp CreateHttp() => new();

    private DirectHttp OpenHttp()
    {
        StopToken.ThrowIfCancellationRequested();
        var http = CreateHttp();
        _http = http; // Available to OnError/Login even if ConfigureHttp fails.
        if (StopToken.IsCancellationRequested)
        {
            ResetHttp();
            StopToken.ThrowIfCancellationRequested();
        }
        ConfigureHttp(http);
        return http;
    }

    protected virtual void ConfigureHttp(DirectHttp http)
    {
        http.BaseAddress = Endpoints.Origin;
        foreach (var (name, value) in Endpoints.DefaultHeaders)
            http.SetScopedHeader(Endpoints.Origin, name, value);
    }

    protected void ResetHttp() => Interlocked.Exchange(ref _http, null)?.Dispose();

    public override void Dispose()
    {
        try { base.Dispose(); }
        finally { ResetHttp(); }
    }

    // Only the failed HTTP call is retried, not InternalSend or any accepted stream.
    // OnError may return only when it has recovered a confirmed rejection.
    protected HttpResponseMessage Call(Endpoint endpoint)
    {
        DirectHttp? http = null;
        try { return Check(Send(endpoint, http = Http, authenticate: true)); }
        catch (Exception error)
        {
            try
            {
                if (StopToken.IsCancellationRequested || !SameOrigin(endpoint.Uri, Endpoints.Origin))
                    throw;
                OnError(error);
                http = null;
                return Check(Send(endpoint, http = Http, authenticate: true));
            }
            catch
            {
                // Release a session whose initial configuration/recovery failed.
                // Ordinary HTTP failures do not themselves invalidate a configured session.
                if (http is null) ResetHttp();
                throw;
            }
        }
    }

    protected virtual void OnError(Exception error) => ExceptionDispatchInfo.Capture(error).Throw();

    // Authentication and signed transfers must inspect their own result, without
    // provider bearer headers, automatic login or recursive recovery. Metadata only.
    protected HttpResponseMessage SendUnchecked(Endpoint endpoint, DirectHttp http) =>
        Send(endpoint, http, authenticate: false);

    private HttpResponseMessage Send(Endpoint endpoint, DirectHttp http, bool authenticate)
    {
        StopToken.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(endpoint.Method, endpoint.Uri)
        {
            Content = endpoint.Content?.Invoke()
        };
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (authenticate && SameOrigin(endpoint.Uri, Endpoints.Origin))
            foreach (var (name, value) in RequestHeaders) headers[name] = value;
        if (endpoint.Headers is not null)
            foreach (var (name, value) in endpoint.Headers) headers[name] = value;
        foreach (var (name, value) in headers)
        {
            if (request.Headers.TryAddWithoutValidation(name, value)) continue;
            if (request.Content is null) throw new InvalidOperationException($"Content header without body: {name}");
            request.Content.Headers.Remove(name);
            request.Content.Headers.Add(name, value);
        }

        request.Options.Set(DirectHttp.ContextIdOptionKey, Conversation?.Id);
        request.Options.Set(DirectHttp.CorrelationIdOptionKey, Turn?.Id);
        request.Options.Set(DirectHttp.MetadataOnlyOptionKey, endpoint.Sensitive || !authenticate);
        return http.SendAsync(request, StopToken).GetAwaiter().GetResult();
    }

    private static bool SameOrigin(Uri a, Uri b) =>
        Uri.Compare(a, b, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped,
            StringComparison.OrdinalIgnoreCase) == 0;

    private static HttpResponseMessage Check(HttpResponseMessage response)
    {
        try { return response.EnsureSuccessStatusCode(); }
        catch { response.Dispose(); throw; }
    }

    protected string ReadText(HttpResponseMessage response) =>
        response.Content.ReadAsStringAsync(StopToken).GetAwaiter().GetResult();

    protected T ReadJson<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(ReadText(response))!;

    protected IEnumerable<ResponseEvent> ReadEvents(HttpResponseMessage response)
    {
        using var stream = response.Content.ReadAsStreamAsync(StopToken).GetAwaiter().GetResult();
        // BCL SSE parser handles data lines, event types, comments and delimiters.
        // Consume its cancellable reader through the synchronous integration boundary.
        var reader = SseParser.Create(stream).EnumerateAsync(StopToken).GetAsyncEnumerator();
        try
        {
            while (reader.MoveNextAsync().AsTask().GetAwaiter().GetResult())
                yield return new ResponseEvent(reader.Current.EventType, reader.Current.Data);
        }
        finally { reader.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }

    protected void TransferUpload(string url, string path, string mime, JsonNode? uploadHeaders)
    {
        var headers = (uploadHeaders as JsonObject)?.ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
        var endpoint = new Endpoint(HttpMethod.Put, TransferUri(url), () =>
        {
            var content = new StreamContent(File.OpenRead(path));
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(mime);
            return content;
        }, headers, Sensitive: true);
        using var response = Check(SendUnchecked(endpoint, Http));
    }

    protected IntegrationOutputFile TransferDownload(string url, string name)
    {
        var endpoint = new Endpoint(HttpMethod.Get, TransferUri(url),
            Headers: new Dictionary<string, string> { ["Accept"] = "*/*" }, Sensitive: true);
        using var response = Check(SendUnchecked(endpoint, Http));
        var path = Path.GetTempFileName();
        try
        {
            using var target = File.Create(path);
            response.Content.CopyToAsync(target, StopToken).GetAwaiter().GetResult();
            return new IntegrationOutputFile(path, Path.GetFileName(name.Replace('\\', '/')),
                response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream");
        }
        catch { File.Delete(path); throw; }
    }

    private static Uri TransferUri(string url)
    {
        var uri = new Uri(url, UriKind.Absolute);
        if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
            throw new InvalidDataException("Invalid signed transfer destination.");
        return uri;
    }
}

public sealed record ResponseEvent(string Event, string Data);

// A completed endpoint is a request description, not a consumed HttpRequestMessage.
// It creates fresh content on a safe retry. Complete materializes JSON and headers.
public sealed record Endpoint(HttpMethod Method, Uri Uri, Func<HttpContent>? Content = null,
    IReadOnlyDictionary<string, string>? Headers = null, bool Sensitive = false);

public sealed class Endpoint<T>(Func<T, Endpoint> complete)
{
    public Endpoint Complete(T data) => complete(data);
}

public abstract class EndpointCollection(IntegrationConnection config, string origin)
{
    protected IntegrationConnection Config { get; } = config;
    public Uri Origin { get; } = new(origin);
    // DefaultHeaders are ordinary origin-scoped headers. Authentication belongs in RequestHeaders.
    public virtual IReadOnlyDictionary<string, string> DefaultHeaders { get; } =
        new Dictionary<string, string>();

    protected string Url(string path) => new Uri(Origin, path).AbsoluteUri;
    protected static string Escape(string value) => Uri.EscapeDataString(value);

    protected Endpoint Get(string path, IReadOnlyDictionary<string, string>? headers = null,
        bool sensitive = false) => new(HttpMethod.Get, new Uri(Url(path)), Headers: headers, Sensitive: sensitive);

    protected Endpoint<T> Post<T>(string path, Func<T, JsonNode> body,
        Func<T, IReadOnlyDictionary<string, string>>? headers = null, bool sensitive = false) => new(data =>
    {
        var json = body(data).ToJsonString();
        return new Endpoint(HttpMethod.Post, new Uri(Url(path)),
            () => new StringContent(json, Encoding.UTF8, "application/json"), headers?.Invoke(data), sensitive);
    });

    protected Endpoint PostForm(string path, IReadOnlyDictionary<string, string> fields,
        bool sensitive = false) => new(HttpMethod.Post, new Uri(Url(path)),
            () => new FormUrlEncodedContent(fields), Sensitive: sensitive);
}

// Moved unchanged from provider sketches; not coupled to HTTP or to any integration.
public abstract class Decoder
{
    protected List<JsonNode?> Data { get; } = [];
    public void Feed(string rawData) => Data.Add(JsonNode.Parse(rawData));
}

public static class JsonRead
{
    public static JsonNode? Get(this JsonNode? node, string key) => (node as JsonObject)?[key];
    public static string? Text(this JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
    public static string? Text(this JsonNode? node, string key) => node.Get(key).Text();
    public static bool? Bool(this JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    public static double? Number(this JsonNode? node) =>
        node is JsonValue v && (v.TryGetValue<double>(out var n) ||
            double.TryParse(node.Text(), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) && double.IsFinite(n) ? n : null;
    public static IEnumerable<JsonNode?> Items(this JsonNode? node, string key) =>
        node.Get(key) is JsonArray array ? array : [];
}
