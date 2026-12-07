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

    public string Start(string executionId, string project) => Run(executionId, project, null, null);

    public string Response(string executionId, string response, string? result) =>
        Run(executionId, null, response, result);

    private string Run(string id, string? project, string? response, string? result)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = "SELECT state FROM executions WHERE id = $id;";
        select.Parameters.AddWithValue("$id", id);
        var existing = select.ExecuteScalar() as string;
        if (existing is not null && response is null)
            return JsonSerializer.Deserialize<WorkflowState>(existing)!.LastOutput;
        if (existing is null && project is null)
            throw new InvalidOperationException("Execute Start before Response.");

        var state = existing is null
            ? WorkflowEngine.Bootstrap(project!)
            : JsonSerializer.Deserialize<WorkflowState>(existing)!;

        // Persist the execution before inserting results (foreign key).
        if (existing is null)
            Save(connection, transaction, id, state);

        var engine = new WorkflowEngine(state, entry => Record(connection, transaction, id, entry));
        var output = response is null ? engine.Start() : engine.Respond(response, result);
        Save(connection, transaction, id, state);
        transaction.Commit();
        return output;
    }

    private static void Save(SqliteConnection connection, SqliteTransaction transaction, string id, WorkflowState state)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO executions(id, state) VALUES ($id, $state)
            ON CONFLICT(id) DO UPDATE SET state = excluded.state;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state));
        command.ExecuteNonQuery();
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
