using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Mezhs.Http.Direct;

public class DirectHttp : IDisposable
{
    public static readonly HttpRequestOptionsKey<Guid?> ContextIdOptionKey = new("Mezhs.Http.ContextId");
    public static readonly HttpRequestOptionsKey<Guid?> CorrelationIdOptionKey = new("Mezhs.Http.CorrelationId");

    private static readonly HashSet<string> SensitiveHeaderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Proxy-Authorization",
        "Cookie",
        "X-Api-Key",
        "X-Auth-Token"
    };

    private readonly Lock _handlerLock = new();
    private readonly bool _useDirectTransport;
    private readonly Dictionary<string, string[]> _defaultHeaders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string[]>> _scopedHeaders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<HttpNetworkLogStore> _logStore;
    private HttpMessageInvoker? _invoker;
    private SocketsHttpHandler? _handler;
    private bool _disposed;

    public DirectHttp()
        : this(HttpConfigLoader.Load(), allocateDirectTransport: true)
    {
    }

    public DirectHttp(string configPath)
        : this(HttpConfigLoader.Load(configPath), allocateDirectTransport: true)
    {
    }

    public DirectHttp(HttpClientConfig config)
        : this(config, allocateDirectTransport: true)
    {
    }

    protected DirectHttp(HttpClientConfig config, bool allocateDirectTransport)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _useDirectTransport = allocateDirectTransport;
        _logStore = new Lazy<HttpNetworkLogStore>(() => new HttpNetworkLogStore(Config));
    }

    public HttpClientConfig Config { get; }

    public Uri? BaseAddress { get; set; }

    public Guid? ContextId { get; set; }

    public Guid? CorrelationId { get; set; }

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.Zero;

    public HttpNetworkLogStore NetworkLogStore => _logStore.Value;

    public void SetDefaultHeader(string name, params string[] values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (values is null || values.Length == 0)
        {
            _defaultHeaders.Remove(name);
            return;
        }
        _defaultHeaders[name] = values.ToArray();
    }

    public void SetScopedHeader(Uri originOrUrl, string name, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(originOrUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var origin = NormalizeOrigin(originOrUrl);
        if (!_scopedHeaders.TryGetValue(origin, out var map))
        {
            map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            _scopedHeaders[origin] = map;
        }
        if (values is null || values.Length == 0)
        {
            map.Remove(name);
            return;
        }
        map[name] = values.ToArray();
    }

    public IReadOnlyDictionary<string, string[]> BuildEffectiveRequestHeaders(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var destination = ResolveDestinationUri(request);
        var origin = NormalizeOrigin(destination);

        var merged = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, values) in _defaultHeaders)
        {
            if (SensitiveHeaderNames.Contains(name))
            {
                if (BaseAddress is null || !string.Equals(NormalizeOrigin(BaseAddress), origin, StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            merged[name] = values.ToArray();
        }

        if (_scopedHeaders.TryGetValue(origin, out var scoped))
        {
            foreach (var (name, values) in scoped)
                merged[name] = values.ToArray();
        }

        foreach (var header in request.Headers)
            merged[header.Key] = header.Value.ToArray();

        if (request.Content is not null)
        {
            foreach (var header in request.Content.Headers)
                merged[header.Key] = header.Value.ToArray();
        }

        return merged;
    }

    protected (Guid? ContextId, Guid? CorrelationId) SnapshotCorrelationIds(HttpRequestMessage request)
    {
        var contextId = request.Options.TryGetValue(ContextIdOptionKey, out var reqCtx) ? reqCtx : ContextId;
        var correlationId = request.Options.TryGetValue(CorrelationIdOptionKey, out var reqCorr) ? reqCorr : CorrelationId;
        return (contextId, correlationId);
    }

    protected Uri ResolveDestinationUri(HttpRequestMessage request)
    {
        var uri = request.RequestUri;
        if (uri is null)
            throw new InvalidOperationException("RequestUri must be specified.");
        if (!uri.IsAbsoluteUri)
        {
            if (BaseAddress is null)
                throw new InvalidOperationException("RequestUri must be an absolute URL when BaseAddress is not set.");
            uri = new Uri(BaseAddress, uri);
        }
        if (!uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Unsupported URI scheme '{uri.Scheme}'. Only http and https are allowed.");
        }
        return uri;
    }

    public virtual async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);

        if (!_useDirectTransport)
            throw new InvalidOperationException("DirectHttp transport is disabled on this derived instance.");

        var (contextId, correlationId) = SnapshotCorrelationIds(request);
        var destinationUri = ResolveDestinationUri(request);
        var effectiveHeaders = BuildEffectiveRequestHeaders(request);

        using var outboundRequest = CloneForDirectDispatch(request, destinationUri, effectiveHeaders);
        CapturingRequestContent? capturedRequestContent = null;
        if (request.Content is not null)
        {
            capturedRequestContent = new CapturingRequestContent(request.Content, Config.MaxCapturedRequestBodyBytes);
            outboundRequest.Content = capturedRequestContent;
        }

        var logId = Guid.NewGuid().ToString("D");
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();

        // Fail-closed pre-dispatch write: if SQLite write fails, do NOT dispatch the HTTP request.
        NetworkLogStore.BeginRequest(new HttpLogStartRecord(
            Id: logId,
            Source: "DirectHttp",
            SessionId: null,
            ContextId: contextId,
            CorrelationId: correlationId,
            RequestKey: logId,
            Hop: 0,
            Method: outboundRequest.Method.Method,
            Url: destinationUri.ToString(),
            RequestHeaders: effectiveHeaders,
            RequestContentType: request.Content?.Headers.ContentType?.ToString(),
            StartedAt: startedAt));

        var timeout = RequestTimeout > TimeSpan.Zero
            ? RequestTimeout
            : TimeSpan.FromSeconds(Config.DefaultRequestTimeoutSeconds);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);

        HttpResponseMessage response;
        try
        {
            var invoker = GetOrCreateInvoker();
            response = await invoker.SendAsync(outboundRequest, linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested || linkedCts.IsCancellationRequested)
        {
            stopwatch.Stop();
            var status = ct.IsCancellationRequested ? "Cancelled" : "Failed";
            var errorCode = ct.IsCancellationRequested ? "cancelled" : "timeout";
            TryFinalizeFailure(logId, status, null, null, null, capturedRequestContent, startedAt, stopwatch.ElapsedMilliseconds, errorCode, ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            TryFinalizeFailure(logId, "Failed", null, null, null, capturedRequestContent, startedAt, stopwatch.ElapsedMilliseconds, "transport_error", ex.Message);
            throw;
        }

        var responseHeaders = ExtractHeaders(response);
        var responseContentType = response.Content?.Headers.ContentType?.ToString();

        try
        {
            NetworkLogStore.RecordHeaders(new HttpLogHeadersRecord(
                Id: logId,
                StatusCode: (int)response.StatusCode,
                ResponseHeaders: responseHeaders,
                ResponseContentType: responseContentType));
        }
        catch
        {
            response.Dispose();
            throw;
        }

        var originalContent = response.Content;
        if (originalContent is not null)
        {
            var innerStream = await originalContent.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var capturingStream = new CapturingResponseStream(
            innerStream,
            Config.MaxCapturedResponseBodyBytes,
            (bytesRead, truncated, preview, streamError, cancelled, eofReached) =>
            {
                stopwatch.Stop();
                var terminalStatus = cancelled
                    ? "Cancelled"
                    : streamError is not null
                        ? "Failed"
                        : eofReached
                            ? "Completed"
                            : "Cancelled";
                NetworkLogStore.CompleteRequest(new HttpLogCompletionRecord(
                    Id: logId,
                    Status: terminalStatus,
                    StatusCode: (int)response.StatusCode,
                    ResponseHeaders: responseHeaders,
                    ResponseContentType: responseContentType,
                    RequestBodyBytes: capturedRequestContent?.BytesRead ?? 0,
                    RequestBodyTruncated: capturedRequestContent?.Truncated ?? false,
                    RequestBodyPreview: capturedRequestContent?.GetPreviewBytes(),
                    RequestContentType: request.Content?.Headers.ContentType?.ToString(),
                    ResponseBodyBytes: bytesRead,
                    ResponseBodyTruncated: truncated,
                    ResponseBodyPreview: preview,
                    CompletedAt: DateTimeOffset.UtcNow,
                    DurationMs: stopwatch.ElapsedMilliseconds,
                    CaptureFlags: null,
                    ErrorCode: cancelled ? "cancelled" : streamError is not null ? "stream_error" : eofReached ? null : "disposed_early",
                    ErrorMessage: streamError?.Message));
            });

            var wrappedContent = new StreamContent(capturingStream);
            foreach (var header in originalContent.Headers)
                wrappedContent.Headers.TryAddWithoutValidation(header.Key, header.Value);
            response.Content = wrappedContent;
        }
        else
        {
            stopwatch.Stop();
            NetworkLogStore.CompleteRequest(new HttpLogCompletionRecord(
                Id: logId,
                Status: "Completed",
                StatusCode: (int)response.StatusCode,
                ResponseHeaders: responseHeaders,
                ResponseContentType: null,
                RequestBodyBytes: capturedRequestContent?.BytesRead ?? 0,
                RequestBodyTruncated: capturedRequestContent?.Truncated ?? false,
                RequestBodyPreview: capturedRequestContent?.GetPreviewBytes(),
                RequestContentType: request.Content?.Headers.ContentType?.ToString(),
                ResponseBodyBytes: 0,
                ResponseBodyTruncated: false,
                ResponseBodyPreview: null,
                CompletedAt: DateTimeOffset.UtcNow,
                DurationMs: stopwatch.ElapsedMilliseconds,
                CaptureFlags: null,
                ErrorCode: null,
                ErrorMessage: null));
        }

        return response;
    }

    private void TryFinalizeFailure(
        string logId,
        string status,
        int? statusCode,
        IReadOnlyDictionary<string, string[]>? responseHeaders,
        string? responseContentType,
        CapturingRequestContent? capturedRequest,
        DateTimeOffset startedAt,
        long durationMs,
        string errorCode,
        string errorMessage)
    {
        try
        {
            NetworkLogStore.CompleteRequest(new HttpLogCompletionRecord(
                Id: logId,
                Status: status,
                StatusCode: statusCode,
                ResponseHeaders: responseHeaders,
                ResponseContentType: responseContentType,
                RequestBodyBytes: capturedRequest?.BytesRead ?? 0,
                RequestBodyTruncated: capturedRequest?.Truncated ?? false,
                RequestBodyPreview: capturedRequest?.GetPreviewBytes(),
                RequestContentType: capturedRequest?.OriginalContentType,
                ResponseBodyBytes: 0,
                ResponseBodyTruncated: false,
                ResponseBodyPreview: null,
                CompletedAt: DateTimeOffset.UtcNow,
                DurationMs: durationMs,
                CaptureFlags: null,
                ErrorCode: errorCode,
                ErrorMessage: errorMessage));
        }
        catch
        {
            // Original transport failure takes precedence if both transport and follow-up logging fail.
        }
    }

    private HttpMessageInvoker GetOrCreateInvoker()
    {
        if (_invoker is not null)
            return _invoker;

        lock (_handlerLock)
        {
            if (_invoker is not null)
                return _invoker;

            _handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true,
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };
            _invoker = new HttpMessageInvoker(_handler, disposeHandler: true);
            return _invoker;
        }
    }

    private static HttpRequestMessage CloneForDirectDispatch(
        HttpRequestMessage source,
        Uri destinationUri,
        IReadOnlyDictionary<string, string[]> effectiveHeaders)
    {
        var clone = new HttpRequestMessage(source.Method, destinationUri)
        {
            Version = source.Version,
            VersionPolicy = source.VersionPolicy
        };

        foreach (var (name, values) in effectiveHeaders)
        {
            if (!clone.Headers.TryAddWithoutValidation(name, values))
            {
                // Content headers are copied on CapturingRequestContent.
            }
        }

        return clone;
    }

    public static Dictionary<string, string[]> ExtractHeaders(HttpResponseMessage response)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in response.Headers)
            result[header.Key] = header.Value.ToArray();
        if (response.Content is not null)
        {
            foreach (var header in response.Content.Headers)
                result[header.Key] = header.Value.ToArray();
        }
        return result;
    }

    private static string NormalizeOrigin(Uri uri) =>
        uri.IsAbsoluteUri ? uri.GetLeftPart(UriPartial.Authority) : "";

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;
        _disposed = true;
        if (disposing)
        {
            _invoker?.Dispose();
        }
    }

    private sealed class BoundedCaptureBuffer(int maxCaptureBytes)
    {
        private readonly MemoryStream _preview = new();
        public long TotalBytes { get; private set; }
        public bool Truncated { get; private set; }

        public void Write(ReadOnlySpan<byte> span)
        {
            TotalBytes += span.Length;
            var remaining = maxCaptureBytes - (int)_preview.Length;
            if (remaining > 0 && span.Length > 0)
            {
                var toCopy = Math.Min(remaining, span.Length);
                _preview.Write(span[..toCopy]);
                if (toCopy < span.Length)
                    Truncated = true;
            }
            else if (span.Length > 0)
            {
                Truncated = true;
            }
        }

        public byte[]? GetPreviewBytes() => _preview.Length == 0 ? null : _preview.ToArray();
    }

    private sealed class CapturingRequestContent : HttpContent
    {
        private readonly HttpContent _inner;
        private readonly BoundedCaptureBuffer _buffer;

        public CapturingRequestContent(HttpContent inner, int maxCaptureBytes)
        {
            _inner = inner;
            _buffer = new BoundedCaptureBuffer(maxCaptureBytes);
            foreach (var header in inner.Headers)
                Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        public long BytesRead => _buffer.TotalBytes;
        public bool Truncated => _buffer.Truncated;
        public string? OriginalContentType => _inner.Headers.ContentType?.ToString();
        public byte[]? GetPreviewBytes() => _buffer.GetPreviewBytes();

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            await SerializeToStreamAsync(stream, context, CancellationToken.None).ConfigureAwait(false);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var tee = new TeeWriteStream(stream, _buffer);
            await _inner.CopyToAsync(tee, context, cancellationToken).ConfigureAwait(false);
        }

        protected override bool TryComputeLength(out long length)
        {
            if (_inner.Headers.ContentLength is { } contentLength)
            {
                length = contentLength;
                return true;
            }
            length = 0;
            return false;
        }
    }

    private sealed class TeeWriteStream(Stream inner, BoundedCaptureBuffer buffer) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] data, int offset, int count)
        {
            buffer.Write(data.AsSpan(offset, count));
            inner.Write(data, offset, count);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        {
            buffer.Write(data.Span);
            await inner.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        }

        public override Task WriteAsync(byte[] data, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(data.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private sealed class CapturingResponseStream(
        Stream inner,
        int maxCaptureBytes,
        Action<long, bool, byte[]?, Exception?, bool, bool> onFinalize) : Stream
    {
        private readonly BoundedCaptureBuffer _buffer = new(maxCaptureBytes);
        private bool _finalized;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            try
            {
                var read = inner.Read(buffer, offset, count);
                if (read == 0)
                {
                    FinalizeOnce(null, cancelled: false, eofReached: true);
                    return 0;
                }
                _buffer.Write(buffer.AsSpan(offset, read));
                return read;
            }
            catch (OperationCanceledException ex)
            {
                FinalizeOnce(ex, cancelled: true, eofReached: false);
                throw;
            }
            catch (Exception ex)
            {
                FinalizeOnce(ex, cancelled: false, eofReached: false);
                throw;
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            try
            {
                var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    FinalizeOnce(null, cancelled: false, eofReached: true);
                    return 0;
                }
                _buffer.Write(buffer.Span[..read]);
                return read;
            }
            catch (OperationCanceledException ex)
            {
                FinalizeOnce(ex, cancelled: true, eofReached: false);
                throw;
            }
            catch (Exception ex)
            {
                FinalizeOnce(ex, cancelled: false, eofReached: false);
                throw;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    if (!_finalized)
                        FinalizeOnce(null, cancelled: false, eofReached: false);
                }
                finally
                {
                    inner.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                if (!_finalized)
                    FinalizeOnce(null, cancelled: false, eofReached: false);
            }
            finally
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }
            await base.DisposeAsync().ConfigureAwait(false);
        }

        private void FinalizeOnce(Exception? error, bool cancelled, bool eofReached)
        {
            if (_finalized)
                return;
            _finalized = true;
            onFinalize(
                _buffer.TotalBytes,
                _buffer.Truncated,
                _buffer.GetPreviewBytes(),
                error,
                cancelled,
                eofReached);
        }
    }
}
