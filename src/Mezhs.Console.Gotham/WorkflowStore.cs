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
            CREATE TABLE IF NOT EXISTS workflow_executions (
                id TEXT PRIMARY KEY,
                state TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS workflow_results (
                id INTEGER PRIMARY KEY,
                execution_id TEXT NOT NULL REFERENCES workflow_executions(id),
                source TEXT NOT NULL,
                action TEXT NOT NULL,
                instruction TEXT NOT NULL,
                outcome TEXT NOT NULL,
                result TEXT,
                recorded_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS workflow_checkpoints (
                execution_id TEXT NOT NULL REFERENCES workflow_executions(id),
                position INTEGER NOT NULL,
                state TEXT NOT NULL,
                PRIMARY KEY (execution_id, position)
            );
            """);
    }

    public string Start(string id, string filePath) => StartSession(id, filePath).Output;

    internal WorkflowView StartSession(string id, string filePath)
    {
        var existing = Load(id);
        var path = WorkflowFiles.Resolve(filePath, null);
        if (existing is not null)
        {
            var state = Deserialize(existing);
            state.RestartFile = path;
            var stateToken = Persist(id, existing, state, [], []);
            return CreateView(state, stateToken);
        }
        return Begin(id, existing, path);
    }

    private WorkflowView Begin(string id, string? existing, string path)
    {
        var state = WorkflowEngine.StartState(path);
        return Run(id, existing, state, engine => engine.Start(), truncateAfter: -1,
            initial: existing is null ? null : new InstructionResult("Gotham", "Restart", path, "Complete", null));
    }

    public string Resume(string id, bool includePreviousOutput = true) =>
        ReadSession(id, includePreviousOutput).Output;

    internal WorkflowView ResumeSession(string id) => ReadSession(id, includePreviousOutput: false);

    private WorkflowView ReadSession(string id, bool includePreviousOutput)
    {
        var stateToken = Require(id);
        return CreateView(Deserialize(stateToken), stateToken, includePreviousOutput);
    }

    private static PendingInstruction? GetPending(WorkflowState state) =>
        state.RestartFile is { } path ? RestartQuestion(path) : state.Pending;

    public string Response(string id, string? response, string? result) =>
        RespondToSession(id, response, result).Output;

    internal WorkflowView RespondToSession(string id, string? response, string? result, string? expectedState = null)
    {
        var existing = Require(id);
        if (expectedState is not null && !string.Equals(existing, expectedState, StringComparison.Ordinal))
            throw new InvalidOperationException("The workflow changed since this prompt was displayed. Review the current prompt.");

        var state = Deserialize(existing);
        if (state.RestartFile is { } path)
        {
            if (response == "1")
                return Begin(id, existing, path);
            if (response != "2")
                throw new ArgumentException("Select one of the displayed option numbers.");
            state.RestartFile = null;
            var stateToken = Persist(id, existing, state, [], []);
            return CreateView(state, stateToken);
        }
        return Run(id, existing, state, engine => engine.Respond(response, result));
    }

    public string Execute(string id, string filePath)
    {
        var existing = Require(id);
        var state = Deserialize(existing);
        if (state.RestartFile is not null)
            throw new InvalidOperationException("Resolve the restart question first.");
        return Run(id, existing, state, engine => engine.Execute(filePath)).Output;
    }

    public string StepBack(string id, int count = 1)
    {
        if (count < 1)
            throw new ArgumentOutOfRangeException(nameof(count), "StepBack count must be positive.");
        var existing = Require(id);
        var current = Deserialize(existing);
        if (current.RestartFile is not null)
            throw new InvalidOperationException("Resolve the restart question first.");
        var target = current.Position - count + (current.Ended ? 1 : 0);
        if (target < 0)
            throw new InvalidOperationException("There is no earlier instruction at that distance.");
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state FROM workflow_checkpoints WHERE execution_id = $id AND position = $position;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$position", target);
        var restored = Deserialize(command.ExecuteScalar() as string ??
            throw new InvalidOperationException("The requested checkpoint is unavailable."));
        return Run(id, existing, restored, engine => engine.Restore(), truncateAfter: target,
            initial: new InstructionResult("Gotham", "StepBack", count.ToString(), "Complete",
                $"Restored checkpoint {target}; external actions not undone.")).Output;
    }

    private WorkflowView Run(string id, string? existing, WorkflowState state,
        Func<WorkflowEngine, string> action, long? truncateAfter = null, InstructionResult? initial = null)
    {
        var results = new List<InstructionResult>();
        if (initial is not null)
            results.Add(initial);
        var checkpoints = new List<(long Position, string State)>();
        var engine = new WorkflowEngine(state, results.Add, snapshot =>
            checkpoints.Add((snapshot.Position, JsonSerializer.Serialize(snapshot))));
        // Advance outside the write transaction; reads may perform network I/O.
        var output = action(engine);
        var stateToken = Persist(id, existing, state, results, checkpoints, truncateAfter);
        return new WorkflowView(output, GetPending(state), stateToken);
    }

    private string Persist(string id, string? existing, WorkflowState state,
        IReadOnlyList<InstructionResult> results, IReadOnlyList<(long Position, string State)> checkpoints,
        long? truncateAfter = null)
    {
        var stateToken = JsonSerializer.Serialize(state);
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = existing is null
                ? "INSERT INTO workflow_executions(id, state) VALUES ($id, $state) ON CONFLICT(id) DO NOTHING;"
                : "UPDATE workflow_executions SET state = $state WHERE id = $id AND state = $existing;";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$state", stateToken);
            if (existing is not null)
                command.Parameters.AddWithValue("$existing", existing);
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("The workflow advanced concurrently. Execute Resume.");
        }
        if (truncateAfter is { } lastPosition)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM workflow_checkpoints WHERE execution_id = $id AND position > $position;";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$position", lastPosition);
            command.ExecuteNonQuery();
        }
        foreach (var (position, snapshot) in checkpoints)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO workflow_checkpoints(execution_id, position, state)
                VALUES ($id, $position, $state);
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$position", position);
            command.Parameters.AddWithValue("$state", snapshot);
            command.ExecuteNonQuery();
        }
        foreach (var entry in results)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO workflow_results(execution_id, source, action, instruction, outcome, result, recorded_at)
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
        transaction.Commit();
        return stateToken;
    }

    private string? Load(string id)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state FROM workflow_executions WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string;
    }

    private string Require(string id) => Load(id) ??
        throw new InvalidOperationException($"No workflow found for context '{id}'. Execute Start first.");

    private static WorkflowView CreateView(WorkflowState state, string stateToken, bool includePreviousOutput = true)
    {
        var pending = GetPending(state);
        return new WorkflowView(Display(state, pending, includePreviousOutput), pending, stateToken);
    }
    private static WorkflowState Deserialize(string json) =>
        JsonSerializer.Deserialize<WorkflowState>(json) ?? throw new InvalidOperationException("Invalid stored workflow state.");

    private static PendingInstruction RestartQuestion(string path) => new()
    {
        Prompt = $"Restart the current workflow from '{path}'?",
        Options = ["Yes, restart", "No, resume"]
    };

    private static string Display(WorkflowState state, PendingInstruction? pending, bool includePreviousOutput)
    {
        if (pending is null || (includePreviousOutput && state.RestartFile is null))
            return state.LastOutput;

        var lines = pending.DisplayLines();
        if (pending.RequiresResult)
            lines = lines.Append("Result description required.");
        return string.Join(Environment.NewLine, lines);
    }
}
