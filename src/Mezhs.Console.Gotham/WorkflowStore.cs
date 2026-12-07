using System.Text.Json;
using Microsoft.Data.Sqlite;
using Mezhs.Sqlite;

namespace Mezhs.Console.Gotham;

internal sealed class WorkflowStore
{
    private readonly SqliteDatabase _database;

    public WorkflowStore(string path)
    {
        _database = new SqliteDatabase(path);
        _database.Initialize("""
            CREATE TABLE IF NOT EXISTS executions (
                id TEXT PRIMARY KEY,
                state TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS results (
                id INTEGER PRIMARY KEY,
                execution_id TEXT NOT NULL REFERENCES executions(id),
                source TEXT NOT NULL,
                action TEXT NOT NULL,
                instruction TEXT NOT NULL,
                outcome TEXT NOT NULL,
                result TEXT,
                recorded_at TEXT NOT NULL
            );
            """);
    }

    public string Start(string executionId, string project, bool interactive = false) =>
        Run(executionId, project, null, null, interactive);

    public string Response(string executionId, string response, string? result) =>
        Run(executionId, null, response, result);

    internal PendingInstruction? GetPending(string id) =>
        JsonSerializer.Deserialize<WorkflowState>(Load(id)!)!.Pending;

    private string Run(string id, string? project, string? response, string? result, bool interactive = false)
    {
        var existing = Load(id);
        if (existing is not null && response is null)
            return JsonSerializer.Deserialize<WorkflowState>(existing)!.LastOutput;
        if (existing is null && project is null)
            throw new InvalidOperationException("Execute Start before Response.");

        var state = existing is null
            ? WorkflowEngine.Bootstrap(project!, interactive)
            : JsonSerializer.Deserialize<WorkflowState>(existing)!;

        // Persist the console capability for sessions started before it was added.
        if (state.Frames.Count != 0)
            state.Frames[0].Variables["gothamConsole"] = ["true"];

        // Advance outside the write transaction: instructions may perform network I/O.
        var results = new List<InstructionResult>();
        var engine = new WorkflowEngine(state, results.Add, (path, heading, details) =>
        {
            var history = LoadResults(id);
            history.AddRange(results);
            var unexported = history.Skip(state.ExportedResults).ToArray();
            if (unexported.Length == 0)
                return;
            WorkflowExport.Write(path, id, state.ExportedResults, heading, details, unexported);
            state.ExportedResults = history.Count;
        });
        var output = response is null ? engine.Start(interactive) : engine.Respond(response, result);
        state.Revision++;

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        Save(connection, transaction, id, existing, state);
        foreach (var entry in results)
            Record(connection, transaction, id, entry);
        transaction.Commit();
        return output;
    }

    private List<InstructionResult> LoadResults(string id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT source, action, instruction, outcome, result
            FROM results WHERE execution_id = $id ORDER BY id;
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        var results = new List<InstructionResult>();
        while (reader.Read())
            results.Add(new InstructionResult(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        return results;
    }

    private string? Load(string id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state FROM executions WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string;
    }

    private static void Save(SqliteConnection connection, SqliteTransaction transaction,
        string id, string? existing, WorkflowState state)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (existing is null)
        {
            command.CommandText = """
                INSERT INTO executions(id, state) VALUES ($id, $state)
                ON CONFLICT(id) DO NOTHING;
                """;
        }
        else
        {
            command.CommandText = """
                UPDATE executions SET state = $state WHERE id = $id AND state = $existing;
                """;
            command.Parameters.AddWithValue("$existing", existing);
        }

        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state));
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("The workflow advanced concurrently. Execute Start to see the current instruction.");
    }

    private static void Record(SqliteConnection connection, SqliteTransaction transaction, string id, InstructionResult entry)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO results(execution_id, source, action, instruction, outcome, result, recorded_at)
            VALUES ($id, $source, $action, $instruction, $outcome, $result, $time);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$source", entry.Source);
        command.Parameters.AddWithValue("$action", entry.Action);
        command.Parameters.AddWithValue("$instruction", entry.Instruction);
        command.Parameters.AddWithValue("$outcome", entry.Outcome);
        command.Parameters.AddWithValue("$result", (object?)entry.Result ?? DBNull.Value);
        command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }
}
