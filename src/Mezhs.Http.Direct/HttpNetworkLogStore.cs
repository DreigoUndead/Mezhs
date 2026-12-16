using System.Globalization;
using System.Text.Json;
using Mezhs.Console.Log.Sql;
using Microsoft.Data.Sqlite;

namespace Mezhs.Http.Direct;

public sealed record HttpLogStartRecord(
    string Id,
    string Source,
    string? SessionId,
    Guid? ContextId,
    Guid? CorrelationId,
    string? RequestKey,
    int Hop,
    string Method,
    string Url,
    IReadOnlyDictionary<string, string[]>? RequestHeaders,
    string? RequestContentType,
    DateTimeOffset StartedAt,
    string? CaptureFlags = null);

public sealed record HttpLogHeadersRecord(
    string Id,
    int StatusCode,
    IReadOnlyDictionary<string, string[]>? ResponseHeaders,
    string? ResponseContentType,
    string? Status = null,
    string? CaptureFlags = null);

public sealed record HttpLogCompletionRecord(
    string Id,
    string Status,
    int? StatusCode,
    IReadOnlyDictionary<string, string[]>? ResponseHeaders,
    string? ResponseContentType,
    long RequestBodyBytes,
    bool RequestBodyTruncated,
    byte[]? RequestBodyPreview,
    string? RequestContentType,
    long ResponseBodyBytes,
    bool ResponseBodyTruncated,
    byte[]? ResponseBodyPreview,
    DateTimeOffset CompletedAt,
    long DurationMs,
    string? CaptureFlags,
    string? ErrorCode,
    string? ErrorMessage);

public sealed class HttpNetworkLogStore
{
    public const string TableName = "HttpRequests";

    private readonly LogSql _logSql = new();
    private readonly Lock _initLock = new();
    private readonly string _databasePath;
    private readonly HttpRedactor _redactor;
    private bool _initialized;

    public HttpNetworkLogStore(HttpClientConfig config, HttpRedactor? redactor = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        Config = config;
        _databasePath = config.ResolveNetworkLogDatabasePath();
        _redactor = redactor ?? new HttpRedactor(config);
    }

    public HttpClientConfig Config { get; }
    public string DatabasePath => _databasePath;
    public HttpRedactor Redactor => _redactor;

    public void EnsureInitialized()
    {
        if (_initialized)
            return;

        lock (_initLock)
        {
            if (_initialized)
                return;

            _logSql.Migrate(_databasePath, [
                new SqlMigration(1, "CreateHttpRequests", $"""
                    CREATE TABLE IF NOT EXISTS {TableName} (
                        Id TEXT PRIMARY KEY,
                        Source TEXT NOT NULL,
                        SessionId TEXT NULL,
                        ContextId TEXT NULL,
                        CorrelationId TEXT NULL,
                        RequestKey TEXT NULL,
                        Hop INTEGER NOT NULL DEFAULT 0,
                        Method TEXT NOT NULL,
                        Url TEXT NOT NULL,
                        Origin TEXT NOT NULL,
                        Status TEXT NOT NULL,
                        StatusCode INTEGER NULL,
                        StartedAt TEXT NOT NULL,
                        CompletedAt TEXT NULL,
                        DurationMs INTEGER NULL,
                        RequestHeadersJson TEXT NULL,
                        RequestContentType TEXT NULL,
                        RequestBodyBytes INTEGER NOT NULL DEFAULT 0,
                        RequestBodyTruncated INTEGER NOT NULL DEFAULT 0,
                        RequestBodyPreview BLOB NULL,
                        ResponseHeadersJson TEXT NULL,
                        ResponseContentType TEXT NULL,
                        ResponseBodyBytes INTEGER NOT NULL DEFAULT 0,
                        ResponseBodyTruncated INTEGER NOT NULL DEFAULT 0,
                        ResponseBodyPreview BLOB NULL,
                        CaptureFlags TEXT NULL,
                        ErrorCode TEXT NULL,
                        ErrorMessage TEXT NULL
                    );

                    CREATE INDEX IF NOT EXISTS IX_HttpRequests_StartedAt
                        ON {TableName}(StartedAt DESC);
                    CREATE INDEX IF NOT EXISTS IX_HttpRequests_SessionId
                        ON {TableName}(SessionId, StartedAt DESC);
                    CREATE INDEX IF NOT EXISTS IX_HttpRequests_Context_Correlation
                        ON {TableName}(ContextId, CorrelationId);
                    CREATE UNIQUE INDEX IF NOT EXISTS UX_HttpRequests_SessionRequestKeyHop
                        ON {TableName}(Source, SessionId, RequestKey, Hop)
                        WHERE RequestKey IS NOT NULL AND SessionId IS NOT NULL;
                    """)
            ]);
            _initialized = true;
        }
    }

    public void BeginRequest(HttpLogStartRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        EnsureInitialized();

        var safeUrl = _redactor.RedactUrl(record.Url);
        var origin = ExtractOrigin(record.Url);
        var headersJson = _redactor.RedactHeadersJson(record.RequestHeaders);

        using var connection = _logSql.Open(_databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO {TableName} (
                Id, Source, SessionId, ContextId, CorrelationId, RequestKey, Hop,
                Method, Url, Origin, Status, StartedAt,
                RequestHeadersJson, RequestContentType, CaptureFlags
            ) VALUES (
                $id, $source, $sessionId, $contextId, $correlationId, $requestKey, $hop,
                $method, $url, $origin, 'Started', $startedAt,
                $requestHeadersJson, $requestContentType, $captureFlags
            );
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$source", record.Source);
        command.Parameters.AddWithValue("$sessionId", (object?)record.SessionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$contextId", (object?)record.ContextId?.ToString("D") ?? DBNull.Value);
        command.Parameters.AddWithValue("$correlationId", (object?)record.CorrelationId?.ToString("D") ?? DBNull.Value);
        command.Parameters.AddWithValue("$requestKey", (object?)record.RequestKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$hop", record.Hop);
        command.Parameters.AddWithValue("$method", record.Method.ToUpperInvariant());
        command.Parameters.AddWithValue("$url", safeUrl);
        command.Parameters.AddWithValue("$origin", origin);
        command.Parameters.AddWithValue("$startedAt", record.StartedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$requestHeadersJson", (object?)headersJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$requestContentType", (object?)record.RequestContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$captureFlags", (object?)record.CaptureFlags ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void RecordHeaders(HttpLogHeadersRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        EnsureInitialized();

        var responseHeadersJson = _redactor.RedactHeadersJson(record.ResponseHeaders);
        using var connection = _logSql.Open(_databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE {TableName}
            SET Status = COALESCE($status, CASE WHEN Status = 'Started' THEN 'HeadersReceived' ELSE Status END),
                StatusCode = $statusCode,
                ResponseHeadersJson = COALESCE($responseHeadersJson, ResponseHeadersJson),
                ResponseContentType = COALESCE($responseContentType, ResponseContentType),
                CaptureFlags = COALESCE($captureFlags, CaptureFlags)
            WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$status", (object?)record.Status ?? DBNull.Value);
        command.Parameters.AddWithValue("$statusCode", record.StatusCode);
        command.Parameters.AddWithValue("$responseHeadersJson", (object?)responseHeadersJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$responseContentType", (object?)record.ResponseContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$captureFlags", (object?)record.CaptureFlags ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void CompleteRequest(HttpLogCompletionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        EnsureInitialized();

        var responseHeadersJson = _redactor.RedactHeadersJson(record.ResponseHeaders);
        var (safeReqBody, reqRedacted) = _redactor.RedactBodyPreview(record.RequestBodyPreview, record.RequestContentType);
        var (safeResBody, resRedacted) = _redactor.RedactBodyPreview(record.ResponseBodyPreview, record.ResponseContentType);
        var flags = BuildCaptureFlags(record.CaptureFlags, record.RequestBodyTruncated, record.ResponseBodyTruncated, reqRedacted || resRedacted);
        var safeError = string.IsNullOrWhiteSpace(record.ErrorMessage) ? null : _redactor.SanitizeMessage(record.ErrorMessage);

        using var connection = _logSql.Open(_databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE {TableName}
            SET Status = $status,
                StatusCode = COALESCE($statusCode, StatusCode),
                ResponseHeadersJson = COALESCE($responseHeadersJson, ResponseHeadersJson),
                ResponseContentType = COALESCE($responseContentType, ResponseContentType),
                RequestBodyBytes = $requestBodyBytes,
                RequestBodyTruncated = $requestBodyTruncated,
                RequestBodyPreview = COALESCE($requestBodyPreview, RequestBodyPreview),
                RequestContentType = COALESCE($requestContentType, RequestContentType),
                ResponseBodyBytes = $responseBodyBytes,
                ResponseBodyTruncated = $responseBodyTruncated,
                ResponseBodyPreview = COALESCE($responseBodyPreview, ResponseBodyPreview),
                CompletedAt = $completedAt,
                DurationMs = $durationMs,
                CaptureFlags = $captureFlags,
                ErrorCode = $errorCode,
                ErrorMessage = $errorMessage
            WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$status", record.Status);
        command.Parameters.AddWithValue("$statusCode", (object?)record.StatusCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$responseHeadersJson", (object?)responseHeadersJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$responseContentType", (object?)record.ResponseContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$requestBodyBytes", record.RequestBodyBytes);
        command.Parameters.AddWithValue("$requestBodyTruncated", record.RequestBodyTruncated ? 1 : 0);
        command.Parameters.Add("$requestBodyPreview", SqliteType.Blob).Value = (object?)safeReqBody ?? DBNull.Value;
        command.Parameters.AddWithValue("$requestContentType", (object?)record.RequestContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$responseBodyBytes", record.ResponseBodyBytes);
        command.Parameters.AddWithValue("$responseBodyTruncated", record.ResponseBodyTruncated ? 1 : 0);
        command.Parameters.Add("$responseBodyPreview", SqliteType.Blob).Value = (object?)safeResBody ?? DBNull.Value;
        command.Parameters.AddWithValue("$completedAt", record.CompletedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$durationMs", record.DurationMs);
        command.Parameters.AddWithValue("$captureFlags", (object?)flags ?? DBNull.Value);
        command.Parameters.AddWithValue("$errorCode", (object?)record.ErrorCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$errorMessage", (object?)safeError ?? DBNull.Value);
        var affected = command.ExecuteNonQuery();
        if (affected == 0)
            throw new InvalidOperationException($"HttpRequests row '{record.Id}' was not found for completion update.");
    }

    public IReadOnlyList<IReadOnlyDictionary<string, object?>> QueryRows(
        string? whereSql = null,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int limit = 200)
    {
        EnsureInitialized();
        var sql = $"SELECT * FROM {TableName}{(string.IsNullOrWhiteSpace(whereSql) ? "" : " WHERE " + whereSql)} ORDER BY StartedAt ASC LIMIT $limit;";
        var merged = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (parameters is not null)
        {
            foreach (var pair in parameters)
                merged[pair.Key] = pair.Value;
        }
        merged["$limit"] = limit;
        return _logSql.Query(_databasePath, sql, merged).Rows;
    }

    private static string ExtractOrigin(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
        {
            return uri.GetLeftPart(UriPartial.Authority);
        }
        return "";
    }

    private static string? BuildCaptureFlags(
        string? existing,
        bool requestTruncated,
        bool responseTruncated,
        bool redacted)
    {
        var flags = new LinkedList<string>();
        if (!string.IsNullOrWhiteSpace(existing))
        {
            foreach (var part in existing.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!flags.Contains(part))
                    flags.AddLast(part);
            }
        }
        if (requestTruncated && !flags.Contains("request_body_truncated"))
            flags.AddLast("request_body_truncated");
        if (responseTruncated && !flags.Contains("response_body_truncated"))
            flags.AddLast("response_body_truncated");
        if (redacted && !flags.Contains("redacted"))
            flags.AddLast("redacted");
        if (flags.Count == 0)
            flags.AddLast("complete");
        return string.Join(",", flags);
    }
}
