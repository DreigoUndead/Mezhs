using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Mezhs.Browser;
using Mezhs.Sqlite;

namespace Mezhs.Services;

public sealed partial class ChatStore
{
    private static readonly int OwnerPid = Environment.ProcessId;
    private static readonly long OwnerStartedAt = CurrentProcessStart();
    private string RequestHistoryStarts => Path.Combine(_root, ".http-capture-start");

    private sealed record HistoryStart(string Epoch, string ConnectionId, int OwnerPid, long OwnerStartedAt, long OpenedAt);

    private void InitializeRequestHistory()
    {
        _database.Initialize("""
            CREATE TABLE IF NOT EXISTS IntegrationHttpCaptureEpochs (
                Id TEXT PRIMARY KEY,
                ConnectionId TEXT NOT NULL COLLATE NOCASE,
                OwnerPid INTEGER NOT NULL,
                OwnerStartedAt INTEGER NOT NULL,
                LastSequence INTEGER NOT NULL DEFAULT 0,
                CommittedAt INTEGER NOT NULL,
                ClosedAt INTEGER,
                GapFrom INTEGER,
                GapThrough INTEGER
            );
            CREATE INDEX IF NOT EXISTS IX_HttpCaptureEpochs_Connection
                ON IntegrationHttpCaptureEpochs(ConnectionId);
            CREATE TABLE IF NOT EXISTS IntegrationHttpRequests (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                EpochId TEXT NOT NULL REFERENCES IntegrationHttpCaptureEpochs(Id) ON DELETE CASCADE,
                SessionId TEXT NOT NULL,
                RequestId TEXT NOT NULL,
                Hop INTEGER NOT NULL,
                MessageId TEXT COLLATE NOCASE REFERENCES Messages(MessageId) ON DELETE CASCADE,
                StartedAt INTEGER NOT NULL,
                Method TEXT NOT NULL,
                Route TEXT NOT NULL,
                Category TEXT NOT NULL,
                Status INTEGER,
                MediaType TEXT,
                Outcome TEXT,
                DurationMs INTEGER,
                FromCache INTEGER,
                Validation TEXT,
                ResponseShape TEXT,
                RequestSummary TEXT,
                ResponseSummary TEXT,
                UNIQUE(EpochId, SessionId, RequestId, Hop)
            );
            CREATE INDEX IF NOT EXISTS IX_HttpRequests_Message ON IntegrationHttpRequests(MessageId, Id);
            """);

        RecoverRequestHistoryStarts();
        using var connection = _database.Open();
        SqliteDatabase.EnsureColumn(connection, "IntegrationHttpRequests", "RequestSummary", "TEXT");
        SqliteDatabase.EnsureColumn(connection, "IntegrationHttpRequests", "ResponseSummary", "TEXT");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, OwnerPid, OwnerStartedAt FROM IntegrationHttpCaptureEpochs WHERE ClosedAt IS NULL;";
        var ended = new List<string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                if (OwnerExited(reader.GetInt32(1), reader.GetInt64(2))) ended.Add(reader.GetString(0));
        }
        foreach (var epoch in ended) EndRequestHistory(epoch, null);
    }

    internal void StageRequestHistoryStart(string epoch, string connectionId, long openedAt)
    {
        Directory.CreateDirectory(RequestHistoryStarts);
        var marker = Path.Combine(RequestHistoryStarts, epoch + ".json");
        var pending = marker + ".tmp";
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new HistoryStart(epoch, connectionId, OwnerPid, OwnerStartedAt, openedAt), JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(pending, marker);
        }
        finally { File.Delete(pending); }
    }

    internal void BeginRequestHistory(string epoch, string connectionId, long? openedAt = null)
    {
        SaveRequestHistoryStart(new(epoch, connectionId, OwnerPid, OwnerStartedAt, openedAt ?? NowMilliseconds()));
        try { File.Delete(Path.Combine(RequestHistoryStarts, epoch + ".json")); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Could not remove a persisted provider request history start marker.");
        }
    }

    private void SaveRequestHistoryStart(HistoryStart start)
    {
        using var connection = _database.Open();
        Execute(connection, null, """
            INSERT OR IGNORE INTO IntegrationHttpCaptureEpochs(Id, ConnectionId, OwnerPid, OwnerStartedAt, CommittedAt)
            VALUES ($epoch, $connection, $pid, $started, $now);
            """, ("$epoch", start.Epoch), ("$connection", start.ConnectionId), ("$pid", start.OwnerPid),
            ("$started", start.OwnerStartedAt), ("$now", start.OpenedAt));
    }

    private void RecoverRequestHistoryStarts()
    {
        if (!Directory.Exists(RequestHistoryStarts)) return;
        foreach (var marker in Directory.EnumerateFiles(RequestHistoryStarts, "*.json"))
        {
            try
            {
                HistoryStart? start;
                using (var stream = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    start = JsonSerializer.Deserialize<HistoryStart>(stream, JsonOptions);
                if (start is null || !Guid.TryParseExact(start.Epoch, "N", out _) ||
                    Path.GetFileNameWithoutExtension(marker) != start.Epoch || !OwnerExited(start.OwnerPid, start.OwnerStartedAt))
                    continue;
                SaveRequestHistoryStart(start);
                EndRequestHistory(start.Epoch, null);
                File.Delete(marker);
            }
            catch (FileNotFoundException) { }
            catch (JsonException)
            {
                Console.Error.WriteLine("Could not recover a provider request history start marker.");
            }
        }
    }

    internal void ObserveRequestHistory(string epoch, string connectionId, BrowserHttpObservation observation)
    {
        if (observation.SessionId is not { Length: > 0 and <= 48 } ||
            observation.RequestId is not { Length: > 0 and <= 48 } ||
            observation.Hop is < 0 or > 10000 || observation.Sequence <= 0)
            return;

        lock (_writeLock)
        {
            using var connection = _database.Open();
            using var transaction = connection.BeginTransaction();
            var now = NowMilliseconds();
            var updated = Execute(connection, transaction, """
                UPDATE IntegrationHttpCaptureEpochs
                SET GapFrom = CASE WHEN $seq > LastSequence + 1 THEN COALESCE(GapFrom, CommittedAt) ELSE GapFrom END,
                    GapThrough = CASE WHEN $seq > LastSequence + 1 THEN $now ELSE GapThrough END,
                    LastSequence = $seq, CommittedAt = $now
                WHERE Id = $epoch AND ClosedAt IS NULL AND LastSequence < $seq;
                """, ("$epoch", epoch), ("$seq", observation.Sequence), ("$now", now));
            if (updated == 0) return;

            var key = new (string Name, object Value)[]
            {
                ("$epoch", epoch), ("$session", observation.SessionId),
                ("$request", observation.RequestId), ("$hop", observation.Hop)
            };
            if (observation.MessageId is { } messageId && !OwnsHistoryMessage(connection, transaction, messageId, connectionId))
            {
                // A request can acquire its message association after the first network event.
                Execute(connection, transaction, """
                    DELETE FROM IntegrationHttpRequests
                    WHERE EpochId = $epoch AND SessionId = $session AND RequestId = $request AND Hop = $hop;
                    """, key);
                transaction.Commit();
                return;
            }

            if (observation.StartedAt is { } startedAt)
            {
                Execute(connection, transaction, """
                    INSERT OR IGNORE INTO IntegrationHttpRequests
                        (EpochId, SessionId, RequestId, Hop, StartedAt, MessageId, Method, Route, Category, RequestSummary)
                    VALUES ($epoch, $session, $request, $hop, $started, $message, $method, $route, $category, $summary);
                    """, [.. key, ("$started", startedAt), ("$message", NullableValue(observation.MessageId)),
                    ("$method", HistoryLabel(observation.Method, 12) ?? "OTHER"),
                    ("$route", HistoryLabel(observation.Route, 112) ?? "provider request"),
                    ("$category", HistoryLabel(observation.Category, 24) ?? "request"),
                    ("$summary", NullableValue(HistoryLabel(observation.RequestSummary, 384)))]);
            }
            else
            {
                Execute(connection, transaction, """
                    UPDATE IntegrationHttpRequests SET
                        MessageId = COALESCE(MessageId, $message), Status = COALESCE($status, Status),
                        MediaType = COALESCE($media, MediaType), Outcome = COALESCE($outcome, Outcome),
                        DurationMs = COALESCE($duration, DurationMs), FromCache = COALESCE($cache, FromCache),
                        Validation = COALESCE($validation, Validation), ResponseShape = COALESCE($shape, ResponseShape),
                        RequestSummary = COALESCE($requestSummary, RequestSummary),
                        ResponseSummary = COALESCE($summary, ResponseSummary)
                    WHERE EpochId = $epoch AND SessionId = $session AND RequestId = $request AND Hop = $hop;
                    """, [.. key, ("$message", NullableValue(observation.MessageId)),
                    ("$status", NullableValue(observation.Status is >= 100 and <= 599 ? observation.Status : null)),
                    ("$media", NullableValue(HistoryMediaType(observation.MediaType))),
                    ("$outcome", NullableValue(HistoryLabel(observation.Outcome, 36))),
                    ("$duration", NullableValue(observation.DurationMs)), ("$cache", NullableValue(observation.FromCache)),
                    ("$validation", NullableValue(HistoryLabel(observation.Validation, 48))),
                    ("$shape", NullableValue(HistoryLabel(observation.ResponseShape, 48))),
                    ("$requestSummary", NullableValue(HistoryLabel(observation.RequestSummary, 384))),
                    ("$summary", NullableValue(HistoryLabel(observation.ResponseSummary, 384)))]);
            }
            transaction.Commit();
        }
    }

    internal void EndRequestHistory(string epoch, long? finalSequence)
    {
        lock (_writeLock)
        {
            using var connection = _database.Open();
            using var transaction = connection.BeginTransaction();
            Execute(connection, transaction, """
                UPDATE IntegrationHttpCaptureEpochs SET ClosedAt = $now,
                    GapFrom = CASE WHEN $final IS NULL OR LastSequence <> $final
                        THEN COALESCE(GapFrom, CommittedAt) ELSE GapFrom END,
                    GapThrough = CASE WHEN $final IS NULL OR LastSequence <> $final THEN $now ELSE GapThrough END
                WHERE Id = $epoch AND ClosedAt IS NULL;
                """, ("$epoch", epoch), ("$final", NullableValue(finalSequence)), ("$now", NowMilliseconds()));
            Execute(connection, transaction, """
                UPDATE IntegrationHttpRequests SET Outcome = 'interrupted'
                WHERE EpochId = $epoch AND Outcome IS NULL;
                """, ("$epoch", epoch));
            transaction.Commit();
        }
    }

    public IntegrationRequestPage GetIntegrationRequests(string? chatId, string? connectionId,
        long? before, int limit, bool includeAssets)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Id, r.MessageId, e.ConnectionId, r.Method, r.Route, r.Category, r.StartedAt,
                   r.DurationMs, r.Status, r.MediaType, r.Outcome, r.FromCache, r.Validation, r.ResponseShape,
                   r.RequestSummary, r.ResponseSummary
            FROM IntegrationHttpRequests r
            JOIN IntegrationHttpCaptureEpochs e ON e.Id = r.EpochId
            LEFT JOIN Messages m ON m.MessageId = r.MessageId
            WHERE (($chat IS NOT NULL AND m.ChatId = $chat) OR ($connection IS NOT NULL AND e.ConnectionId = $connection))
              AND ($before IS NULL OR r.Id < $before) AND ($assets OR r.Category <> 'asset')
            ORDER BY r.Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$chat", NullableValue(chatId));
        command.Parameters.AddWithValue("$connection", NullableValue(connectionId));
        command.Parameters.AddWithValue("$before", NullableValue(before));
        command.Parameters.AddWithValue("$assets", includeAssets);
        command.Parameters.AddWithValue("$limit", limit + 1);
        var requests = new List<IntegrationRequestEntry>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                requests.Add(new(reader.GetInt64(0), Text(reader, 1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetString(5), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                    reader.IsDBNull(7) ? null : reader.GetInt64(7), reader.IsDBNull(8) ? null : reader.GetInt32(8),
                    Text(reader, 9), Text(reader, 10), reader.IsDBNull(11) ? null : reader.GetBoolean(11),
                    Text(reader, 12), Text(reader, 13), Text(reader, 14), Text(reader, 15)));
        }

        command.CommandText = """
            SELECT e.ConnectionId, e.GapFrom, e.GapThrough FROM IntegrationHttpCaptureEpochs e
            WHERE e.GapFrom IS NOT NULL AND (($connection IS NOT NULL AND e.ConnectionId = $connection)
                OR ($chat IS NOT NULL AND EXISTS (SELECT 1 FROM Messages m
                    WHERE m.ChatId = $chat AND m.ConnectionId = e.ConnectionId)))
            ORDER BY e.GapFrom DESC LIMIT 20;
            """;
        var gaps = new List<IntegrationCaptureGap>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                gaps.Add(new(reader.GetString(0), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1)),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2))));
        }
        if (requests.Count <= limit) return new(requests, null, gaps);
        requests.RemoveAt(limit);
        return new(requests, requests[^1].Id, gaps);
    }

    private static string? Text(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static bool OwnsHistoryMessage(SqliteConnection connection, SqliteTransaction transaction,
        string messageId, string connectionId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM Messages WHERE MessageId = $message AND ConnectionId = $connection COLLATE NOCASE;";
        command.Parameters.AddWithValue("$message", messageId);
        command.Parameters.AddWithValue("$connection", connectionId);
        return command.ExecuteScalar() is not null;
    }

    private static object NullableValue(object? value) => value ?? DBNull.Value;
    private static long NowMilliseconds() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static string? HistoryLabel(string? value, int limit) =>
        value is { Length: > 0 } && value.Length <= limit &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || " /_.+{}-".Contains(character)) ? value : null;

    private static string? HistoryMediaType(string? value) => value?.ToLowerInvariant() switch
    {
        null or "" => null,
        "application/json" or "application/problem+json" or "application/octet-stream" or "application/x-ndjson" or
            "text/event-stream" or "text/html" or "text/plain" or "text/css" or "text/javascript" or "application/javascript"
            => value.ToLowerInvariant(),
        _ => "other"
    };

    private static long CurrentProcessStart()
    {
        using var process = Process.GetCurrentProcess();
        return process.StartTime.ToUniversalTime().Ticks;
    }

    private static bool OwnerExited(int pid, long startedAt)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited || process.StartTime.ToUniversalTime().Ticks != startedAt;
        }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}

public sealed record IntegrationRequestEntry(long Id, string? MessageId, string ConnectionId,
    string Method, string Route, string Category, DateTimeOffset StartedAt, long? DurationMs,
    int? Status, string? MediaType, string? Outcome, bool? FromCache, string? Validation, string? ResponseShape,
    string? RequestSummary, string? ResponseSummary);

public sealed record IntegrationCaptureGap(string ConnectionId, DateTimeOffset From, DateTimeOffset Through);
public sealed record IntegrationRequestPage(IReadOnlyList<IntegrationRequestEntry> Requests,
    long? NextBefore, IReadOnlyList<IntegrationCaptureGap> Gaps);
