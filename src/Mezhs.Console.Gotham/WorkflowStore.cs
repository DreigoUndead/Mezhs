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

    public string Start(string id, string filePath, string[]? arguments = null)
    {
        var existing = Load(id);
        var path = WorkflowFiles.Resolve(filePath, null);
        if (existing is not null)
        {
            var state = Deserialize(existing);
            state.RestartFile = path;
            state.RestartArguments = arguments ?? [];
            Persist(id, existing, state, [], []);
            return Display(state);
        }
        return Begin(id, existing, path, arguments);
    }

    private string Begin(string id, string? existing, string path, string[]? arguments)
    {
        var state = WorkflowEngine.StartState(path, arguments);
        return Run(id, existing, state, engine => engine.Start(), truncateAfter: -1,
            initial: existing is null ? null : new InstructionResult("Gotham", "Restart", path, "Complete", null));
    }

    public string Resume(string id) => Display(ReadState(id));
    internal PendingInstruction? GetPending(string id)
    {
        var state = ReadState(id);
        return state.RestartFile is { } path ? RestartQuestion(path) : state.Pending;
    }

    public string Response(string id, string? response, string? result)
    {
        var existing = Require(id);
        var state = Deserialize(existing);
        if (state.RestartFile is { } path)
        {
            if (response == "1")
                return Begin(id, existing, path, state.RestartArguments);
            if (response != "2")
                throw new ArgumentException("Select one of the displayed option numbers.");
            state.RestartFile = null;
            state.RestartArguments = [];
            Persist(id, existing, state, [], []);
            return Display(state);
        }
        return Run(id, existing, state, engine => engine.Respond(response, result));
    }

    public string Execute(string id, string filePath)
    {
        var existing = Require(id);
        var state = Deserialize(existing);
        if (state.RestartFile is not null)
            throw new InvalidOperationException("Resolve the restart question first.");
        return Run(id, existing, state, engine => engine.Execute(filePath));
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
                $"Restored checkpoint {target}; external actions not undone."));
    }

    private string Run(string id, string? existing, WorkflowState state,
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
        Persist(id, existing, state, results, checkpoints, truncateAfter);
        return output;
    }

    private void Persist(string id, string? existing, WorkflowState state,
        IReadOnlyList<InstructionResult> results, IReadOnlyList<(long Position, string State)> checkpoints,
        long? truncateAfter = null)
    {
        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = existing is null
                ? "INSERT INTO workflow_executions(id, state) VALUES ($id, $state) ON CONFLICT(id) DO NOTHING;"
                : "UPDATE workflow_executions SET state = $state WHERE id = $id AND state = $existing;";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state));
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

    private WorkflowState ReadState(string id) => Deserialize(Require(id));
    private static WorkflowState Deserialize(string json)
    {
        var state = JsonSerializer.Deserialize<WorkflowState>(json) ??
            throw new InvalidOperationException("Invalid stored workflow state.");
        // Migrate old frame handler registrations in outer-to-inner order.
        using (var document = JsonDocument.Parse(json))
        {
            if (!document.RootElement.TryGetProperty("GlobalHandlers", out _) &&
                document.RootElement.TryGetProperty("Frames", out var frames))
            {
                foreach (var frame in frames.EnumerateArray())
                {
                    if (!frame.TryGetProperty("Handlers", out var handlers))
                        continue;
                    var source = frame.GetProperty("Source").GetString()!;
                    var frameId = frame.GetProperty("Id").GetString()!;
                    foreach (var entry in handlers.EnumerateObject())
                    {
                        state.GlobalHandlers[entry.Name] = new GlobalHandler(source,
                            JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonArray>(entry.Value.GetRawText())!);
                        foreach (var block in state.Frames.SelectMany(active => active.Blocks))
                            if (block.HandlerId == frameId + ":" + entry.Name)
                                block.HandlerId = "global:" + entry.Name;
                    }
                }
            }
        }
        // Existing sessions may have persisted the original Retry-only menu.
        if (AddIgnoreOption(state.Pending))
            state.LastOutput = state.LastOutput.TrimEnd() + Environment.NewLine + "2 - Ignore";
        foreach (var frame in state.Frames)
            AddIgnoreOption(frame.Suspended);
        return state;
    }

    private static bool AddIgnoreOption(PendingInstruction? pending)
    {
        if (pending is not { Kind: "Retry", Options: ["Retry"] })
            return false;
        pending.Options = ["Retry", "Ignore"];
        return true;
    }

    private static PendingInstruction RestartQuestion(string path) => new()
    {
        Prompt = $"Restart the current workflow from '{path}'?",
        Options = ["Yes, restart", "No, resume"]
    };

    private static string Display(WorkflowState state)
    {
        if (state.RestartFile is not { } path)
            return state.LastOutput;
        var question = RestartQuestion(path);
        return question.Prompt + Environment.NewLine +
            string.Join(Environment.NewLine, question.Options.Select((option, i) => $"{i + 1} - {option}"));
    }
}
