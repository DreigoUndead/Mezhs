using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mezhs.Http.Direct;

namespace Mezhs.Http.Electron.LogHost;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<int> Main(string[] args)
    {
        global::System.Console.InputEncoding = Encoding.UTF8;
        global::System.Console.OutputEncoding = Encoding.UTF8;

        string? configPath = null;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--config")
                configPath = args[i + 1];
        }

        var config = HttpConfigLoader.Load(configPath);
        var store = new HttpNetworkLogStore(config);

        string? line;
        while ((line = await global::System.Console.In.ReadLineAsync().ConfigureAwait(false)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            LogCommandEnvelope? envelope = null;
            try
            {
                envelope = JsonSerializer.Deserialize<LogCommandEnvelope>(line, JsonOptions);
                if (envelope is null || string.IsNullOrWhiteSpace(envelope.Cmd))
                {
                    WriteAck(envelope?.ReqId, false, "Invalid log command.");
                    continue;
                }

                if (string.Equals(envelope.Cmd, "quit", StringComparison.OrdinalIgnoreCase))
                {
                    WriteAck(envelope.ReqId, true, null);
                    break;
                }

                ExecuteCommand(store, envelope);
                WriteAck(envelope.ReqId, true, null);
            }
            catch (Exception ex)
            {
                WriteAck(envelope?.ReqId, false, ex.Message);
            }
        }

        return 0;
    }

    private static void ExecuteCommand(HttpNetworkLogStore store, LogCommandEnvelope envelope)
    {
        switch (envelope.Cmd.ToLowerInvariant())
        {
            case "ping":
                store.EnsureInitialized();
                break;

            case "begin":
            {
                var r = envelope.Begin ?? throw new InvalidOperationException("Missing begin payload.");
                store.BeginRequest(new HttpLogStartRecord(
                    Id: r.Id,
                    Source: r.Source,
                    SessionId: r.SessionId,
                    ContextId: ParseGuid(r.ContextId),
                    CorrelationId: ParseGuid(r.CorrelationId),
                    RequestKey: r.RequestKey,
                    Hop: r.Hop,
                    Method: r.Method,
                    Url: r.Url,
                    RequestHeaders: r.RequestHeaders,
                    RequestContentType: r.RequestContentType,
                    StartedAt: DateTimeOffset.Parse(r.StartedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    CaptureFlags: r.CaptureFlags));
                break;
            }

            case "headers":
            {
                var r = envelope.Headers ?? throw new InvalidOperationException("Missing headers payload.");
                store.RecordHeaders(new HttpLogHeadersRecord(
                    Id: r.Id,
                    StatusCode: r.StatusCode,
                    ResponseHeaders: r.ResponseHeaders,
                    ResponseContentType: r.ResponseContentType,
                    Status: r.Status,
                    CaptureFlags: r.CaptureFlags));
                break;
            }

            case "complete":
            {
                var r = envelope.Complete ?? throw new InvalidOperationException("Missing complete payload.");
                store.CompleteRequest(new HttpLogCompletionRecord(
                    Id: r.Id,
                    Status: r.Status,
                    StatusCode: r.StatusCode,
                    ResponseHeaders: r.ResponseHeaders,
                    ResponseContentType: r.ResponseContentType,
                    RequestBodyBytes: r.RequestBodyBytes,
                    RequestBodyTruncated: r.RequestBodyTruncated,
                    RequestBodyPreview: DecodeBase64(r.RequestBodyPreviewBase64),
                    RequestContentType: r.RequestContentType,
                    ResponseBodyBytes: r.ResponseBodyBytes,
                    ResponseBodyTruncated: r.ResponseBodyTruncated,
                    ResponseBodyPreview: DecodeBase64(r.ResponseBodyPreviewBase64),
                    CompletedAt: DateTimeOffset.Parse(r.CompletedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    DurationMs: r.DurationMs,
                    CaptureFlags: r.CaptureFlags,
                    ErrorCode: r.ErrorCode,
                    ErrorMessage: r.ErrorMessage));
                break;
            }

            default:
                throw new InvalidOperationException($"Unknown command '{envelope.Cmd}'.");
        }
    }

    private static Guid? ParseGuid(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : Guid.Parse(value);

    private static byte[]? DecodeBase64(string? value) =>
        string.IsNullOrEmpty(value) ? null : Convert.FromBase64String(value);

    private static void WriteAck(string? reqId, bool ok, string? error)
    {
        var ack = JsonSerializer.Serialize(new LogAckEnvelope(reqId, ok, error), JsonOptions);
        global::System.Console.Out.WriteLine(ack);
        global::System.Console.Out.Flush();
    }

    private sealed record LogCommandEnvelope(
        string? ReqId,
        string Cmd,
        BeginPayload? Begin = null,
        HeadersPayload? Headers = null,
        CompletePayload? Complete = null);

    private sealed record BeginPayload(
        string Id,
        string Source,
        string? SessionId,
        string? ContextId,
        string? CorrelationId,
        string? RequestKey,
        int Hop,
        string Method,
        string Url,
        Dictionary<string, string[]>? RequestHeaders,
        string? RequestContentType,
        string StartedAt,
        string? CaptureFlags);

    private sealed record HeadersPayload(
        string Id,
        int StatusCode,
        Dictionary<string, string[]>? ResponseHeaders,
        string? ResponseContentType,
        string? Status,
        string? CaptureFlags);

    private sealed record CompletePayload(
        string Id,
        string Status,
        int? StatusCode,
        Dictionary<string, string[]>? ResponseHeaders,
        string? ResponseContentType,
        long RequestBodyBytes,
        bool RequestBodyTruncated,
        string? RequestBodyPreviewBase64,
        string? RequestContentType,
        long ResponseBodyBytes,
        bool ResponseBodyTruncated,
        string? ResponseBodyPreviewBase64,
        string CompletedAt,
        long DurationMs,
        string? CaptureFlags,
        string? ErrorCode,
        string? ErrorMessage);

    private sealed record LogAckEnvelope(
        [property: JsonPropertyName("reqId")] string? ReqId,
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("error")] string? Error);
}
