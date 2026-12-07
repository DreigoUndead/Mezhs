using Microsoft.Data.Sqlite;
using Mezhs.Console;

namespace Mezhs.Console.Gotham;

internal static class WorkflowTests
{
    public static string Run()
    {
        TestAgentIdentity();
        var directory = Path.Combine(Path.GetTempPath(), "gotham-" + Guid.NewGuid().ToString("N"));
        var workflow = Path.Combine(directory, "workflow");
        var overrides = Path.Combine(directory, "overrides");
        var database = Path.Combine(directory, "test.sqlite");
        Directory.CreateDirectory(workflow);
        Directory.CreateDirectory(overrides);
        try
        {
            File.WriteAllText(Path.Combine(workflow, "init.yaml"), """
                Global:
                  Do:
                    Any:
                      Fail:
                        - Do: Handle global failure.
                Instructions:
                  - Set: parent
                    Value: original
                  - Execute: "[workflow]/child.yaml"
                    Arguments: "[taskType]"
                    Set: answer
                    Complete:
                      - Do: Child procedure returned.
                  - If: answer = true
                    Yes:
                      - Do: "Parent: [parent]; missing: [childOnly]."
                  - Ask: Repeat?
                    Yes:
                      - Do: Repeat work.
                        Fail:
                          - Do: Handle local failure.
                      - Loop
                  - Do: Trigger global.
                  - Read: "[workflow]/document.md"
                  - Do: Inspect document.
                  - Read: "[workflow]/document.md"
                  - End
                  - Do: Unreachable.
                """);
            File.WriteAllText(Path.Combine(workflow, "child.yaml"), "- Do: Wrong file.");
            File.WriteAllText(Path.Combine(overrides, "child.yaml"), """
                Global:
                  Do:
                    Any:
                      Fail:
                        - Do: Handle child failure.
                Instructions:
                  - Do: "Child argument: [arguments], parent: [parent]."
                  - Set: parent
                    Value: changed
                  - Set: childOnly
                    Value: local
                  - Set: answer
                    Value: true
                  - Return: answer
                """);
            var document = Path.Combine(workflow, "document.md");
            File.WriteAllText(document, "first version");
            string Start(string id = "agent") => new WorkflowStore(database).Start(id, directory);
            string Respond(string value, string? result = null) =>
                new WorkflowStore(database).Response("agent", value, result);

            var startup = Start();
            Contains(startup, "Execute the instruction presented by Gotham.");
            Contains(startup, "What type of task is this?");
            Contains(Start("independent"), "What type of task is this?");
            Contains(Respond("1"), "Gotham repository root");
            Contains(Respond(directory), "project workflow root");
            Contains(Respond(overrides), "What is your environment?");
            Contains(Respond("1"), "Child argument: New change, parent: original.");
            // Every call constructs a new store, as separate CLI processes would.
            Contains(Start(), "Child argument:");
            try
            {
                Respond("1");
                throw new Exception("Do without a result was accepted.");
            }
            catch (ArgumentException) { }
            Contains(Respond("2", "child problem"), "Handle child failure.");
            Contains(Respond("1", "child corrected"), "Child procedure returned.");
            Contains(Respond("1", "child returned"), "Parent: original; missing: #undefined.");
            Contains(Respond("1", "scope verified"), "Repeat?");
            Contains(Respond("1"), "Repeat work.");
            Contains(Respond("2", "local problem"), "Handle local failure.");
            Contains(Respond("1", "corrected"), "Repeat?");
            Contains(Respond("2"), "Trigger global.");
            Contains(Respond("2", "global problem"), "Handle global failure.");
            Contains(Respond("1", "handled"), "first version");
            File.WriteAllText(document, "second version");
            var ended = Respond("1", "read");
            Contains(ended, "second version");
            Contains(ended, "Execution ended.");
            if (ended.Contains("Unreachable"))
                throw new Exception("End did not terminate execution.");
            using var connection = new SqliteConnection($"Data Source={database}");
            connection.Open();
            using var query = connection.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM results WHERE execution_id = 'agent' AND action = 'Do' AND outcome = 'Fail';";
            if (Convert.ToInt32(query.ExecuteScalar()) != 3)
                throw new Exception("Failed action results were not persisted.");
            return "PASS: persisted responses, isolated agents, overrides, scoped variables, return, handlers, loops, repeated Read, End.";
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestAgentIdentity()
    {
        var parentName = MezhsExecutionContext.ParentExecutionIdVariable;
        var executionName = MezhsExecutionContext.ExecutionIdVariable;
        var previousParent = Environment.GetEnvironmentVariable(parentName);
        var previousExecution = Environment.GetEnvironmentVariable(executionName);
        try
        {
            Environment.SetEnvironmentVariable(parentName, "agent-one");
            Environment.SetEnvironmentVariable(executionName, "101");
            if (GothamApplication.ExecutionId != "agent-one")
                throw new Exception("Gotham did not use the agent execution ID.");
            Environment.SetEnvironmentVariable(executionName, "102");
            if (GothamApplication.ExecutionId != "agent-one")
                throw new Exception("Shell command changed the Gotham execution ID.");
            Environment.SetEnvironmentVariable(parentName, "agent-two");
            if (GothamApplication.ExecutionId != "agent-two")
                throw new Exception("Independent agent identity was not preserved.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(parentName, previousParent);
            Environment.SetEnvironmentVariable(executionName, previousExecution);
        }
    }

    private static void Contains(string actual, string expected)
    {
        if (!actual.Contains(expected, StringComparison.Ordinal))
            throw new Exception($"Expected '{expected}' in '{actual}'.");
    }
}
