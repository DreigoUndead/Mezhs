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

    public string Start(string executionId, string project, bool interactive = false,
        string? entryPoint = "init.yaml") =>
        Run(executionId, new WorkflowStart(project, entryPoint, interactive), null, null, confirmRestart: true);

    internal string ResumeOrStart(string executionId, string project, string? entryPoint) =>
        Run(executionId, new WorkflowStart(project, entryPoint, true), null, null);

    public string Resume(string executionId) =>
        Display(ReadState(executionId));

    public string Response(string executionId, string response, string? result) =>
        Run(executionId, null, response, result);

    private WorkflowState ReadState(string id) =>
        JsonSerializer.Deserialize<WorkflowState>(Load(id)
            ?? throw new InvalidOperationException($"No workflow found for context '{id}'."))!;

    private static PendingInstruction RestartQuestion(WorkflowStart request) => new()
    {
        Prompt = $"An existing workflow execution was found. Do you really want to restart from the beginning ({request.EntryPoint ?? "select entry point"})?",
        Options = ["Yes, restart", "No, resume"]
    };

    internal PendingInstruction? GetPending(string id)
    {
        var state = ReadState(id);
        return state.Restart is { } restart ? RestartQuestion(restart) : state.Pending;
    }

    private static string Display(WorkflowState state)
    {
        if (state.Restart is not { } restart)
            return state.LastOutput;
        var question = RestartQuestion(restart);
        return question.Prompt + Environment.NewLine
            + string.Join(Environment.NewLine, question.Options.Select((option, i) => $"{i + 1} - {option}"));
    }

    private string Run(string id, WorkflowStart? start, string? response, string? result,
        bool confirmRestart = false)
    {
        var existing = Load(id);
        var previous = existing is null ? null : JsonSerializer.Deserialize<WorkflowState>(existing)!;

        if (previous is not null && start is not null)
        {
            if (!confirmRestart || previous.Restart is not null)
                return Display(previous);

            previous.Restart = start with { EntryPoint = start.EntryPoint is null
                ? null : WorkflowFiles.NormalizeEntryPoint(start.EntryPoint) };
            previous.Revision++;
            Persist(id, existing, previous, []);
            return Display(previous);
        }

        if (previous is null && start is null)
            throw new InvalidOperationException($"No workflow found for context '{id}'.");

        var results = new List<InstructionResult>();
        if (previous?.Restart is { } restart)
        {
            if (response == "2")
            {
                previous.Restart = null;
                previous.Revision++;
                Persist(id, existing, previous, []);
                return Display(previous);
            }
            if (response != "1")
                throw new ArgumentException("Select one of the displayed option numbers.");
            start = restart;
            results.Add(new InstructionResult("Gotham", "Restart",
                "Restart the workflow from the beginning.", "Complete", restart.EntryPoint));
        }

        var state = start is null
            ? previous!
            : WorkflowEngine.Bootstrap(start.Project, start.Interactive, start.EntryPoint);
        if (start is not null && previous is not null)
        {
            // Previous results remain in SQLite. A new run exports only its own results.
            state.Revision = previous.Revision;
            state.ExportedResults = LoadResults(id).Count;
        }

        // Persist the console capability for sessions started before it was added.
        if (state.Frames.Count != 0)
            state.Frames[0].Variables["gothamConsole"] = ["true"];

        // Advance outside the write transaction: instructions may perform network I/O.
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
        var output = start is not null ? engine.Start(start.Interactive) : engine.Respond(response!, result);
        state.Revision++;

        Persist(id, existing, state, results);
        return output;
    }

    private void Persist(string id, string? existing, WorkflowState state, IReadOnlyList<InstructionResult> results)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        Save(connection, transaction, id, existing, state);
        foreach (var entry in results)
            Record(connection, transaction, id, entry);
        transaction.Commit();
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
            throw new InvalidOperationException("The workflow advanced concurrently. Execute Resume to see the current instruction.");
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
