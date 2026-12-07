using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mezhs.Integrations;

public enum HttpResultFormat { Json, Text, ServerSentEvents, Ndjson, HeadersOnly }

// Endpoint metadata is independent of the HTTP transport and any browser session.
public sealed record HttpEndpoint<TRequest, TResponse>(
    HttpMethod Method,
    string Path,
    HttpResultFormat Format = HttpResultFormat.Json,
    Func<string, TResponse>? Interpret = null,
    string? Accept = null,
    string? NativeHook = null,
    object? NativeArgs = null)
{
    // Fixed route label for direct HTTP history, with identifiers replaced by placeholders.
    public string? HistoryRoute { get; init; }
}

public sealed record HttpTransportRequest(
    string Method, string Path, string? Body, string? Accept,
    bool Stream = false, string? NativeHook = null, object? NativeArgs = null,
    string? TurnMessageId = null, bool HeadersOnly = false)
{
    [JsonIgnore]
    public string? HistoryRoute { get; init; }

    [JsonIgnore]
    public CancellationToken RetirementToken { get; init; }
}

public sealed record HttpTransportResponse(
    int StatusCode, string Body, string? ContentType = null,
    string? ProviderCode = null, int? RetryAfterMs = null);

public sealed class IntegrationHttpException(
    string method, string path, int statusCode, string? providerCode, int? retryAfterMs)
    : HttpRequestException($"HTTP {method} {path} failed with status {statusCode}.",
        null, (HttpStatusCode)statusCode)
{
    public string? ProviderCode { get; } = providerCode;
    public int? RetryAfterMs { get; } = retryAfterMs;
}


public sealed record HttpTransferProgress(string State, string? Detail = null);

/// <summary>
/// Transport-neutral typed HTTP mechanics. Does not own browser authentication,
/// provider session state, retries or the meaning of provider events.
/// </summary>
public sealed class IntegrationHttpClient(
    Func<HttpTransportRequest, Action<HttpTransferProgress>?, CancellationToken,
        Task<HttpTransportResponse>> execute,
    Func<HttpTransportRequest, Action<string>, Action<HttpTransferProgress>?, CancellationToken,
        Task<HttpTransportResponse>>? executeStream = null,
    IDisposable? lifetime = null) : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public static readonly HttpRequestOptionsKey<string> HistoryRouteOption = new("Mezhs.ProviderHttpHistory.Route");
    public const int MaxResponseBytes = 16 * 1024 * 1024;

    public Task<TResponse> GetAsync<TResponse>(
        string path, CancellationToken cancellationToken = default) =>
        CallAsync(new HttpEndpoint<object, TResponse>(HttpMethod.Get, path),
            request: null, cancellationToken: cancellationToken);

    public Task<TResponse> PostAsync<TRequest, TResponse>(
        string path, TRequest request, CancellationToken cancellationToken = default) =>
        CallAsync(new HttpEndpoint<TRequest, TResponse>(HttpMethod.Post, path),
            request, cancellationToken: cancellationToken);

    public Task<TResponse> PatchAsync<TRequest, TResponse>(
        string path, TRequest request, CancellationToken cancellationToken = default) =>
        CallAsync(new HttpEndpoint<TRequest, TResponse>(HttpMethod.Patch, path),
            request, cancellationToken: cancellationToken);

    public async Task<TResponse> CallAsync<TRequest, TResponse>(
        HttpEndpoint<TRequest, TResponse> endpoint,
        TRequest? request,
        Action<HttpTransferProgress>? reportProgress = null,
        CancellationToken cancellationToken = default,
        CancellationToken retirementToken = default)
    {
        var transportRequest = BuildRequest(endpoint, request, retirementToken: retirementToken);
        cancellationToken.ThrowIfCancellationRequested();
        // Exactly one transport invocation. A failed or ambiguous mutation is never replayed.
        var response = await execute(transportRequest, reportProgress, cancellationToken);
        EnsureSuccess(transportRequest, response);
        if (Encoding.UTF8.GetByteCount(response.Body) > MaxResponseBytes)
            throw new InvalidOperationException("HTTP response exceeded the 16 MiB limit.");

        if (endpoint.Interpret is not null)
            return endpoint.Interpret(response.Body);
        if (endpoint.Format != HttpResultFormat.Json)
        {
            if (typeof(TResponse) == typeof(string))
                return (TResponse)(object)response.Body;
            throw new InvalidOperationException(
                "Non-JSON endpoints require a typed response interpreter or a string response.");
        }
        return JsonSerializer.Deserialize<TResponse>(response.Body, JsonOptions)
            ?? throw new InvalidOperationException("HTTP response was empty or could not be decoded.");
    }

    public async Task<HttpTransportResponse> CallStreamAsync<TRequest, TResponse>(
        HttpEndpoint<TRequest, TResponse> endpoint,
        TRequest? request,
        Action<string> onEvent,
        string? turnMessageId = null,
        Action<HttpTransferProgress>? reportProgress = null,
        CancellationToken cancellationToken = default,
        CancellationToken retirementToken = default)
    {
        ArgumentNullException.ThrowIfNull(onEvent);
        var transportRequest = BuildRequest(endpoint, request, stream: true, turnMessageId, retirementToken);
        if (executeStream is null)
            throw new NotSupportedException("This HTTP transport does not support live stream events.");
        cancellationToken.ThrowIfCancellationRequested();
        // Exactly one dispatch; never replay a possibly delivered mutation.
        var response = await executeStream(transportRequest, onEvent, reportProgress, cancellationToken);
        EnsureSuccess(transportRequest, response);
        return response;
    }

    private static HttpTransportRequest BuildRequest<TRequest, TResponse>(
        HttpEndpoint<TRequest, TResponse> endpoint, TRequest? request,
        bool stream = false, string? turnMessageId = null, CancellationToken retirementToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ValidatePath(endpoint.Path);
        var method = endpoint.Method.Method.ToUpperInvariant();
        if (method is not ("GET" or "POST" or "PATCH"))
            throw new NotSupportedException($"HTTP method '{method}' is not supported.");
        if (method == "GET" && request is not null)
            throw new ArgumentException("GET endpoints do not accept request bodies.", nameof(request));
        if (endpoint.Format == HttpResultFormat.HeadersOnly &&
            (method != "GET" || endpoint.Interpret is null))
            throw new ArgumentException("Headers-only GET endpoints require an explicit response interpreter.", nameof(endpoint));
        var accept = endpoint.Accept;
        if (stream)
        {
            accept = endpoint.Format switch
            {
                HttpResultFormat.ServerSentEvents => "text/event-stream",
                HttpResultFormat.Ndjson => "application/x-ndjson",
                _ => throw new ArgumentException("Streaming requires an SSE or NDJSON endpoint.", nameof(endpoint))
            };
            if (endpoint.Accept is not null && endpoint.Accept != accept)
                throw new ArgumentException("Streaming accept type does not match the endpoint format.", nameof(endpoint));
        }
        if (accept is not null && (accept.Contains('\r') || accept.Contains('\n')))
            throw new ArgumentException("Accept must not contain line breaks.", nameof(endpoint));
        var body = request is null ? null : JsonSerializer.Serialize(request, JsonOptions);
        return new HttpTransportRequest(method, endpoint.Path, body, accept, stream,
            endpoint.NativeHook, endpoint.NativeArgs, turnMessageId,
            endpoint.Format == HttpResultFormat.HeadersOnly)
        {
            HistoryRoute = endpoint.HistoryRoute,
            RetirementToken = retirementToken
        };
    }

    private static void EnsureSuccess(HttpTransportRequest request, HttpTransportResponse response)
    {
        if (response.StatusCode is < 200 or >= 300)
            throw new IntegrationHttpException(request.Method, request.Path, response.StatusCode,
                response.ProviderCode, response.RetryAfterMs);
    }

    public void Dispose() => lifetime?.Dispose();

    public static IntegrationHttpClient ForHttpClient(HttpClient client, Action<HttpRequestMessage, string> bodyOutcome)
    {
        ArgumentNullException.ThrowIfNull(client);
        return new IntegrationHttpClient(async (request, progress, cancellationToken) =>
        {
            using var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Path);
            if (request.HistoryRoute is { } historyRoute)
                message.Options.Set(HistoryRouteOption, historyRoute);
            if (request.Body is not null)
                message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
            if (request.Accept is not null)
                message.Headers.TryAddWithoutValidation("Accept", request.Accept);
            using var response = await client.SendAsync(
                message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            try
            {
                var body = request.HeadersOnly ? "" : await ReadBodyAsync(response, progress, cancellationToken);
                bodyOutcome(message, "completed");
                return new HttpTransportResponse((int)response.StatusCode, body,
                    response.Content.Headers.ContentType?.MediaType);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                bodyOutcome(message, "cancelled");
                throw;
            }
            catch
            {
                bodyOutcome(message, "body_failure");
                throw;
            }
        }, lifetime: client);
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response,
        Action<HttpTransferProgress>? progress, CancellationToken cancellationToken)
    {
        await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int count;
        while ((count = await contentStream.ReadAsync(chunk, cancellationToken)) != 0)
        {
            if (buffer.Length + count > MaxResponseBytes)
                throw new InvalidOperationException("HTTP response exceeded the 16 MiB limit.");
            buffer.Write(chunk, 0, count);
            progress?.Invoke(new HttpTransferProgress("retrieving", $"Received {buffer.Length} bytes."));
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !path.StartsWith("/", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains("://", StringComparison.Ordinal) ||
            path.Contains('\\') ||
            path.Contains('\r') || path.Contains('\n') ||
            path.Contains('#'))
            throw new ArgumentException("HTTP path must be origin-relative and cannot contain fragments.", nameof(path));
    }
}

/// <summary>Parse SSE data blocks and NDJSON records without assuming provider event meaning.</summary>
public static class HttpStreamData
{
    public static IReadOnlyList<string> Sse(string text)
    {
        var events = new List<string>();
        var data = new List<string>();
        using var reader = new StringReader(text);
        string? line;
        void Complete()
        {
            if (data.Count == 0) return;
            var joined = string.Join("\n", data);
            if (joined != "[DONE]") events.Add(joined);
            data.Clear();
        }
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0) { Complete(); continue; }
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var value = line[5..];
                data.Add(value.StartsWith(' ') ? value[1..] : value);
            }
        }
        Complete();
        return events;
    }

    public static IReadOnlyList<string> Ndjson(string text) =>
        text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();
}
