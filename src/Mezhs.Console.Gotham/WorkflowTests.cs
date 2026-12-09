using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Data.Sqlite;
using Mezhs.Console;

namespace Mezhs.Console.Gotham;

internal static class WorkflowTests
{
    public static string Run()
    {
        TestRemoteDirectoryListing();
        var directory = Path.Combine(Path.GetTempPath(), "gotham-" + Guid.NewGuid().ToString("N"));
        var workflow = Path.Combine(directory, "workflow");
        var overrides = Path.Combine(directory, "overrides");
        var database = Path.Combine(directory, "test.sqlite");
        Directory.CreateDirectory(workflow);
        Directory.CreateDirectory(overrides);
        Directory.CreateDirectory(Path.Combine(directory, "environments", "mezhs"));
        Directory.CreateDirectory(Path.Combine(directory, "environments", "codex"));
        Directory.CreateDirectory(Path.Combine(directory, "environments", "new-environment"));
        File.WriteAllText(Path.Combine(directory, "environments", "not-an-environment.txt"), "");
        try
        {
            File.WriteAllText(Path.Combine(workflow, "global.yaml"), """
                - Execute: "[workflow]/[entryPoint]"
                """);
            File.WriteAllText(Path.Combine(workflow, "init.yaml"), """
                Global:
                  Do:
                    Any:
                      Fail:
                        - Print: Global failure information.
                        - Do: Handle global failure.
                Instructions:
                  - Set: taskType
                    Question: What type of task is this?
                    Options: [New change, Assigned role, Bug fix, Research, Other]
                  - Set: parent
                    Value: original
                  - Print: "Parent information: [parent]."
                  - Execute: "[workflow]/child.yaml"
                    Arguments: "[taskType]"
                    Set: answer
                    Complete:
                      - Do: Child procedure returned.
                  - If: answer = true
                    Yes:
                      - If: "childOnly = #undefined"
                        Yes:
                          - Do: "Parent: [parent]; child variable is absent."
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
                  - Print: Child information.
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
            Contains(startup, "Gotham repository root");
            if (startup.Contains("What type of task is this?"))
                throw new Exception("Task classification belongs to the external workflow.");
            Contains(Start("independent"), "Gotham repository root");
            Contains(Respond(directory), "workflow override directory");
            var environment = Respond(overrides);
            Contains(environment, "What is your environment?");
            Contains(environment, "1 - codex");
            Contains(environment, "2 - mezhs");
            Contains(environment, "3 - new-environment");
            Contains(environment, "4 - other");
            if (environment.Contains("not-an-environment.txt"))
                throw new Exception("Directory options included a file.");
            Contains(Respond("2"), "What type of task is this?");
            var child = Respond("1");
            Contains(child, "Parent information: original." + Environment.NewLine
                + "Child information." + Environment.NewLine
                + "Child argument: New change, parent: original.");
            // Every call constructs a new store, as separate CLI processes would.
            Contains(Start(), "Do you really want to restart");
            Contains(new WorkflowStore(database).Start("agent", directory), "Do you really want to restart");
            Contains(Respond("2"), "Child argument:");
            try
            {
                Respond("1");
                throw new Exception("Do without a result was accepted.");
            }
            catch (ArgumentException) { }
            var childFailure = Respond("2", "child problem");
            Contains(childFailure, "Handle child failure.");
            if (childFailure.Contains("Global failure information.") || childFailure.Contains("Child information."))
                throw new Exception("Print output leaked into another response or an overridden handler ran.");
            Contains(Respond("1", "child corrected"), "Child procedure returned.");
            Contains(Respond("1", "child returned"), "Parent: original; child variable is absent.");
            Contains(Respond("1", "scope verified"), "Repeat?");
            Contains(Respond("1"), "Repeat work.");
            Contains(Respond("2", "local problem"), "Handle local failure.");
            Contains(Respond("1", "corrected"), "Repeat?");
            Contains(Respond("2"), "Trigger global.");
            Contains(Respond("2", "global problem"), "Global failure information."
                + Environment.NewLine + "Handle global failure.");
            var next = Respond("1", "handled");
            Contains(next, "first version");
            if (next.Contains("Global failure information."))
                throw new Exception("Print output was repeated.");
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
            query.CommandText = "SELECT COUNT(*) FROM results WHERE execution_id = 'agent' AND action = 'Print' AND outcome = 'Complete';";
            if (Convert.ToInt32(query.ExecuteScalar()) != 3)
                throw new Exception("Print instructions were not recorded.");
            TestDeterministicActions(directory);
            TestAgentIdentity(directory, database);
            TestIndependentAdvancement(directory, database);
            TestInteractive(directory, database);
            TestInteractiveProject(directory);
            TestInteractiveWithoutOverrides(directory, database);
            TestInteractiveReadRetry(directory, database);
            TestRootValidation(directory, database);
            TestWorkflowExport(directory, database);
            TestRestartAndEntryPoint(directory, database);
            TestScriptExecution(directory, database);
            TestGlobalVariables(directory, database);
            return "PASS: persisted responses, stable chat context, isolated agents, overrides, scoped and global variables, return, handlers, loops, repeated Read, Print, End, independent advancement, interactive session, bootstrap root validation, workflow export, restart confirmation, entry points, global script handlers, script arguments and output, missing-variable recovery.";
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }


    private static void TestGlobalVariables(string directory, string database)
    {
        var overrides = Path.Combine(directory, "global variables overrides");
        Directory.CreateDirectory(overrides);
        File.WriteAllText(Path.Combine(overrides, "global.yaml"), """
            Global:
              Variables: [project, workspace, operating]
            Instructions:
              - Set: workspace
                Value: "[project]"
              - Set: operating
                Value: "#undefined"
              - Execute: "[workflow]/global-variables.yaml"
              - Print: "After return: [workspace]; [operating]"
            """);
        File.WriteAllText(Path.Combine(overrides, "global-variables.yaml"), """
            - Set: local
              Value: parent
            - Execute: "[workflow]/global-child.yaml"
              Set: taskName
            - Print: "Task: [taskName]; local: [local]"
            - Set: operating
              Value: "[workspace]/.docs/changes/current/[taskName]"
            - Read: "[operating]/specification.md"
            - Do: Verify paths.
            """);
        File.WriteAllText(Path.Combine(overrides, "global-child.yaml"), """
            - Set: local
              Value: child
            - Execute: "[workflow]/global-workspace.sh"
              Arguments: "[project]"
              Set: workspace
            - Set: taskName
              Value: task
            - Return: taskName
            """);
        File.WriteAllText(Path.Combine(overrides, "global-workspace.sh"),
            "printf '%s/worktree\\n' \"$1\"\n");
        var task = Path.Combine(directory, "worktree", ".docs", "changes", "current", "task");
        Directory.CreateDirectory(task);
        File.WriteAllText(Path.Combine(task, "specification.md"), "Worktree specification.");
        const string id = "global-variables";
        var store = new WorkflowStore(database);
        store.Start(id, directory, entryPoint: "global-variables.yaml");
        store.Response(id, directory, null);
        store.Response(id, overrides, null);
        var pending = store.Response(id, "2", null);
        Contains(pending, "Task: task; local: parent");
        Contains(pending, "Worktree specification.");
        Contains(pending, "Verify paths.");
        var resumed = new WorkflowStore(database);
        Contains(resumed.Resume(id), "Verify paths.");
        var ended = resumed.Response(id, "1", "Verified");
        Contains(ended, $"After return: {directory}/worktree; {directory}/worktree/.docs/changes/current/task");
        Contains(ended, "Execution ended.");
    }

    private static void TestScriptExecution(string directory, string database)
    {
        var overrides = Path.Combine(directory, "script overrides");
        var workflow = Path.Combine(directory, "workflow");
        Directory.CreateDirectory(overrides);
        File.WriteAllText(Path.Combine(overrides, "global.yaml"), """
            Global:
              Execute:
                Any:
                  Fail:
                    - Print: Global script failure.
            Instructions:
              - Execute: "[workflow]/[entryPoint]"
            """);
        File.WriteAllText(Path.Combine(overrides, "script-test.yaml"), """
            - If: "required = #undefined"
              Yes:
                - Print: Required value is absent.
            - Execute: "[workflow]/capture.sh"
              Arguments: ["[required]", "two words"]
              Set: captured
            - Print: "Captured: [captured]"
            - Execute: "[workflow]/capture-scalar.sh"
              Arguments: "one scalar argument"
              Set: scalar
            - Print: "Scalar: [scalar]"
            - Execute: "[workflow]/failure.sh"
            - Execute: "[workflow]/missing-script.sh"
            - Do: Continue after script failures.
            """);
        File.WriteAllText(Path.Combine(workflow, "capture.sh"), "exit 99\n");
        File.WriteAllText(Path.Combine(overrides, "capture.sh"), "printf '%s|%s' \"$1\" \"$2\"\n");
        File.WriteAllText(Path.Combine(overrides, "capture-scalar.sh"), "printf '%s' \"$1\"\n");
        File.WriteAllText(Path.Combine(overrides, "failure.sh"), "echo diagnostic >&2\nexit 7\n");
        const string id = "script-test";
        var store = new WorkflowStore(database);
        store.Start(id, directory, entryPoint: "script-test.yaml");
        store.Response(id, directory, null);
        store.Response(id, overrides, null);
        var pending = store.Response(id, "2", null);
        Contains(pending, "Required value is absent.");
        Contains(pending, "Workflow variable \"required\" is not set.");
        if (new WorkflowStore(database).Resume(id) != pending)
            throw new Exception("Missing-variable prompt was not persisted.");
        Reject(() => new WorkflowStore(database).Response(id, "#undefined", null), "valid value");
        var output = new WorkflowStore(database).Response(id, "value with spaces", null);
        Contains(output, "Captured: value with spaces|two words");
        Contains(output, "Scalar: one scalar argument");
        Contains(output, "Exit code: 7");
        Contains(output, "diagnostic");
        Contains(output, "Exit code: Not started");
        Contains(output, "Continue after script failures.");
        if (output.Split("Global script failure.").Length != 3)
            throw new Exception("Global handler did not run for both script failures.");
        Contains(new WorkflowStore(database).Response(id, "1", "verified"), "Execution ended.");
    }

    private static void TestDeterministicActions(string directory)
    {
        var source = Path.Combine(directory, "deterministic.yaml");
        string Run(string yaml)
        {
            var frame = WorkflowFiles.Parse(source, yaml);
            frame.Variables["project"] = [directory];
            var state = new WorkflowState { Frames = [frame] };
            return new WorkflowEngine(state, _ => { }, (_, _, _) => { }).Start();
        }

        File.WriteAllText(Path.Combine(directory, "present.txt"), "present");
        var output = Run("""
            - Set: step
              Value: "1"
            - Set: step
              Value: "[step] + 2"
            - Set: step
              Value: "[step] - 1"
            - Set: label
              Value: "ordinary + text"
            - Print: "Step [step]; [label]"
            - If: "Exists([project]/present.txt)"
              Yes:
                - Print: File exists.
              No:
                - Print: Wrong file result.
            - If: "Exists([project]/workflow/)"
              Yes:
                - Print: Directory exists.
            - If: "Exists([project]/missing.txt)"
              No:
                - Print: File absent.
              Yes:
                - Print: Wrong missing result.
            - End
            """);
        Contains(output, "Step 2; ordinary + text");
        Contains(output, "File exists.");
        Contains(output, "Directory exists.");
        Contains(output, "File absent.");
        Contains(output, "Execution ended.");
        if (output.Contains("Wrong file result.") || output.Contains("Wrong missing result."))
            throw new Exception("Exists selected the wrong branch.");
        Contains(Run("""
            - Set: step
              Value: "[missing] + 1"
            """), "Workflow variable \"missing\" is not set.");
        Reject(() => Run("""
            - Set: missing
              Value: not-a-number
            - Set: step
              Value: "[missing] + 1"
            """), "Invalid integer operands");
        Reject(() => Run("""
            - If: "Exists(https://example.org/file)"
            """), "resolved local path");
    }

    private static void TestRestartAndEntryPoint(string directory, string database)
    {
        const string id = "restart-test";
        var overrides = Path.Combine(directory, "restart-overrides");
        Directory.CreateDirectory(overrides);
        var roles = Path.Combine(directory, "workflow", "Roles");
        var overrideRoles = Path.Combine(overrides, "Roles");
        Directory.CreateDirectory(roles);
        Directory.CreateDirectory(overrideRoles);
        File.WriteAllText(Path.Combine(roles, "Standalone.yaml"), "- Do: Main standalone.");
        File.WriteAllText(Path.Combine(overrideRoles, "Standalone.yaml"), """
            - Do: Override standalone.
            - Ask: Finish?
            - End
            """);

        var store = new WorkflowStore(database);
        Reject(() => store.Start("bad-entry", directory, entryPoint: "../outside.yaml"), "relative workflow");
        store.Start(id, directory);
        store.Response(id, directory, null);
        store.Response(id, "", null);
        var original = store.Response(id, "2", null);
        Contains(original, "What type of task is this?");

        // A second process can cancel restart without consuming the workflow answer.
        var confirmation = store.Start(id, directory, entryPoint: "Roles/Standalone.yaml");
        Contains(confirmation, "Roles/Standalone.yaml");
        Contains(confirmation, "2 - No, resume");
        if (new WorkflowStore(database).Start(id, directory) != confirmation
            || store.Resume(id) != confirmation)
            throw new Exception("Repeated Start changed the pending restart request.");
        Reject(() => store.Response(id, "99", null), "option numbers");
        if (new WorkflowStore(database).Response(id, "2", null) != original)
            throw new Exception("Declining restart changed the current workflow output.");
        if (store.Resume(id) != original)
            throw new Exception("Resume changed the pending question.");

        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM results WHERE execution_id = 'restart-test';";
        var before = Convert.ToInt32(query.ExecuteScalar());

        store.Start(id, directory, entryPoint: "Roles/Standalone.yaml");
        Contains(new WorkflowStore(database).Response(id, "1", null), "Gotham repository root");
        if (Convert.ToInt32(query.ExecuteScalar()) <= before)
            throw new Exception("Restart removed execution history or did not record the restart.");
        store.Response(id, directory, null);
        store.Response(id, overrides, null);
        var direct = store.Response(id, "2", null);
        Contains(direct, "Override standalone.");
        if (direct.Contains("What type of task is this?") || direct.Contains("Main standalone."))
            throw new Exception("Custom entry point did not bypass init or respect override precedence.");
        Contains(store.Response(id, "1", "standalone completed"), "Finish?");
        Contains(store.Response(id, "1", null), "Execution ended.");
        Contains(store.Start(id, directory), "Do you really want to restart");
        Contains(store.Response(id, "2", null), "Execution ended.");

        var project = Path.Combine(directory, "interactive-entry-project");
        Directory.CreateDirectory(project);
        const string interactiveId = "interactive-entry";
        Contains(store.ResumeOrStart(interactiveId, project, null), "Gotham repository root");
        var resumed = store.Response(interactiveId, directory, null);
        Contains(resumed, "What is your environment?");
        if (store.ResumeOrStart(interactiveId, project, null) != resumed)
            throw new Exception("Interactive recovery requested a restart.");
        var entryQuestion = store.Response(interactiveId, "2", null);
        Contains(entryQuestion, "Workflow entry point");
        Reject(() => store.Response(interactiveId, "../invalid.yaml", null), "relative workflow");
        try
        {
            store.Response(interactiveId, "missing.yaml", null);
            throw new Exception("Missing entry point was accepted.");
        }
        catch (FileNotFoundException ex)
        {
            Contains(ex.Message, "No matching file");
        }
        if (store.Resume(interactiveId) != entryQuestion)
            throw new Exception("Invalid entry point advanced initialization.");
        Contains(store.Response(interactiveId, "Roles/Standalone.yaml", null), "Main standalone.");
    }

    private static void TestWorkflowExport(string directory, string database)
    {
        var overrides = Path.Combine(directory, "export-overrides");
        Directory.CreateDirectory(overrides);
        var path = Path.Combine(directory, "steps.md");
        File.WriteAllText(path, "# Steps" + Environment.NewLine + "Existing manual record.");
        File.WriteAllText(Path.Combine(overrides, "init.yaml"), """
            - If: gothamConsole = true
              Yes:
                - Do: First work.
              No:
                - Do: Manual-only work.
            - Export: "[project]/steps.md"
              Heading: "#1 — Plan"
              Details: "Environment: [environment]"
            - Do: Second work.
            - Export: "[project]/steps.md"
              Heading: "#2 — Design"
            - End
            """);
        var store = new WorkflowStore(database);
        const string id = "export-test";
        store.Start(id, directory);
        store.Response(id, directory, null);
        store.Response(id, overrides, null);
        Contains(store.Response(id, "2", null), "First work.");
        Contains(store.Response(id, "2", "first failure"), "Second work.");
        var first = File.ReadAllText(path);
        Contains(first, "Existing manual record.");
        Contains(first, "### #1 — Plan");
        Contains(first, "Environment: mezhs");
        Contains(first, "Fail — first failure");
        if (first.Contains("Manual-only work.") || first.Contains("Second work."))
            throw new Exception("Export contains unexecuted work.");
        Contains(store.Response(id, "1", "second result"), "Execution ended.");
        var second = File.ReadAllText(path);
        Contains(second, "### #2 — Design");
        Contains(second, "Complete — second result");
        if (second.Split("first failure").Length != 2)
            throw new Exception("Export duplicated a previously exported result.");

        var retry = Path.Combine(directory, "retry-export.md");
        WorkflowExport.Write(retry, id, 0, "Retry", "", [new("source", "Do", "Work", "Fail", "old result")]);
        WorkflowExport.Write(retry, id, 0, "Retry", "", [new("source", "Do", "Work", "Complete", "new result")]);
        var replay = File.ReadAllText(retry);
        Contains(replay, "Complete — new result");
        if (replay.Contains("old result") || replay.Split("### Retry").Length != 2)
            throw new Exception("Export retry did not replace its checkpoint.");
    }

    private static void TestRootValidation(string directory, string database)
    {
        var store = new WorkflowStore(database);
        const string id = "root-validation";
        var missingRoot = Path.Combine(directory, "missing");
        var incompleteRoot = Path.Combine(directory, "incomplete");
        var incompleteWorkflow = Path.Combine(incompleteRoot, "workflow");
        Directory.CreateDirectory(incompleteWorkflow);
        File.WriteAllText(Path.Combine(incompleteWorkflow, "other.yaml"), "- End");

        var first = store.Start(id, directory);
        Reject(() => store.Response(id, "", null), "required");
        Reject(() => store.Response(id, missingRoot, null), "Cannot access workflow root");
        Reject(() => store.Response(id, incompleteRoot, null), "init.yaml");
        if (store.Resume(id) != first)
            throw new Exception("Invalid main root advanced the workflow.");

        var second = store.Response(id, directory, null);
        Reject(() => store.Response(id, missingRoot, null), "Cannot access workflow root");
        Reject(() => store.Response(id, Path.Combine(incompleteWorkflow, "other.yaml"), null),
            "Cannot access workflow root");
        if (store.Resume(id) != second)
            throw new Exception("Invalid project override advanced the workflow.");

        Contains(store.Response(id, "", null), "4 - other");
        Contains(store.Response(id, "4", null), "What type of task is this?");

        // An existing, completely empty directory is a valid override.
        var empty = Path.Combine(directory, "empty-overrides");
        Directory.CreateDirectory(empty);
        store.Start("empty-override", directory);
        store.Response("empty-override", directory, null);
        Contains(store.Response("empty-override", empty, null), "What is your environment?");
        Contains(store.Response("empty-override", "2", null), "What type of task is this?");
    }

    private static void Reject(Action action, string message)
    {
        try
        {
            action();
            throw new Exception("Invalid workflow root was accepted.");
        }
        catch (ArgumentException ex)
        {
            Contains(ex.Message, message);
        }
    }

    private static void TestInteractiveWithoutOverrides(string directory, string database)
    {
        var project = Path.Combine(directory, "project-without-overrides");
        Directory.CreateDirectory(project);
        var store = new WorkflowStore(database);
        store.Start("no-interactive-overrides", project, interactive: true, entryPoint: null);
        var next = store.Response("no-interactive-overrides", directory, null);
        Contains(next, "What is your environment?");
        Contains(store.Response("no-interactive-overrides", "2", null), "Workflow entry point");
        Contains(store.Response("no-interactive-overrides", "", null), "What type of task is this?");
    }

    private static void TestInteractiveProject(string directory)
    {
        var project = Path.Combine(directory, "selected-project");
        var nested = Path.Combine(project, "src", "bin", "Debug", "net10.0");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(Path.Combine(project, ".git"));
        using var input = new StringReader("missing-project" + Environment.NewLine + Environment.NewLine);
        using var output = new StringWriter();
        if (InteractiveWorkflow.SelectProject(nested, input, output) != project)
            throw new Exception("Interactive mode did not select the repository root.");
        Contains(output.ToString(), "ERROR:");
        Contains(output.ToString(), $"Target project directory [{project}]");

        var untracked = Path.Combine(directory, "new-project");
        Directory.CreateDirectory(untracked);
        using var explicitInput = new StringReader(untracked + Environment.NewLine);
        if (InteractiveWorkflow.SelectProject(nested, explicitInput, output) != untracked)
            throw new Exception("Interactive mode rejected a project without Git or Gotham metadata.");
    }

    private static void TestInteractiveReadRetry(string directory, string database)
    {
        var project = Path.Combine(directory, "retry-project");
        var overrides = Path.Combine(project, ".gotham", "workflow");
        Directory.CreateDirectory(overrides);
        File.WriteAllText(Path.Combine(overrides, "init.yaml"), """
            - Ask: Read optional file?
              Yes:
                - Read: "[project]/missing-file-for-retry.md"
            - Do: Continue work.
            - End
            """);

        var store = new WorkflowStore(database);
        using var input = new StringReader(string.Join(Environment.NewLine,
            directory, "2", "", "1", "2", "1", "work completed") + Environment.NewLine);
        using var output = new StringWriter();
        InteractiveWorkflow.Run(store, "interactive-read-retry", project, input, output);

        var text = output.ToString();
        Contains(text, "ERROR: No matching file");
        if (text.Split("Read optional file?").Length != 3)
            throw new Exception("The failed question was not redisplayed exactly once.");
        Contains(text, "Continue work.");
        Contains(text, "Execution ended.");

        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT COUNT(*) FROM results
            WHERE execution_id = 'interactive-read-retry'
              AND instruction = 'Read optional file?' AND outcome = 'Yes';
            """;
        if (Convert.ToInt32(query.ExecuteScalar()) != 0)
            throw new Exception("The failed advancement was persisted.");
    }

    private static void TestInteractive(string directory, string database)
    {
        var project = Path.Combine(directory, "interactive-project");
        var overrides = Path.Combine(project, ".gotham", "workflow");
        Directory.CreateDirectory(overrides);
        var roles = Path.Combine(directory, "workflow", "Roles");
        Directory.CreateDirectory(roles);
        File.WriteAllText(Path.Combine(roles, "Plan.yaml"), """
            - Print: Interactive workflow.
            - Ask: Continue?
            - Do: Perform work.
            - End
            """);
        File.WriteAllText(Path.Combine(overrides, "init.yaml"), """
            - Execute: "[workflow]/Roles/Plan.yaml"
            """);

        var store = new WorkflowStore(database);
        using var input = new StringReader(string.Join(Environment.NewLine,
            "", directory, "2", "", "invalid", "1", "1", "work completed") + Environment.NewLine);
        using var output = new StringWriter();
        InteractiveWorkflow.Run(store, "interactive", project, input, output);

        var text = output.ToString();
        Contains(text, "Follow the instructions presented by Gotham in this window.");
        Contains(text, "The Gotham repository root is required.");
        if (text.Contains("workflow override directory") || text.Contains("ERROR: No matching file"))
            throw new Exception("Interactive mode prompted for overrides or failed to resolve the shared role.");
        Contains(text, "Interactive workflow.");
        Contains(text, "Continue?");
        Contains(text, "Select one of the displayed option numbers.");
        Contains(text, "Perform work.");
        Contains(text, "Result: ");
        Contains(text, "Execution ended.");
        if (text.Contains("Gotham.exe Response") || store.GetPending("interactive") is not null)
            throw new Exception("Interactive workflow did not complete without CLI commands.");

        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT result FROM results
            WHERE execution_id = 'interactive' AND action = 'Do';
            """;
        if (query.ExecuteScalar() as string != "work completed")
            throw new Exception("Interactive result was not persisted.");
    }

    private static void TestIndependentAdvancement(string directory, string database)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var overrides = Path.Combine(directory, "slow-overrides");
        Directory.CreateDirectory(overrides);
        File.WriteAllText(Path.Combine(overrides, "init.yaml"), $"""
            - Read: "http://127.0.0.1:{port}/document.md"
            - Do: Continue after slow read.
            """);

        new WorkflowStore(database).Start("slow", directory);
        new WorkflowStore(database).Response("slow", directory, null);
        new WorkflowStore(database).Response("slow", overrides, null);
        new WorkflowStore(database).Start("fast", directory);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var requestReceived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseResponse = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))) { }
            requestReceived.SetResult(true);
            await releaseResponse.Task.WaitAsync(timeout.Token);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\nslow"), timeout.Token);
        });

        var slow = Task.Run(() => new WorkflowStore(database).Response("slow", "2", null));
        Task<string> fast = Task.FromResult("");
        try
        {
            requestReceived.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            fast = Task.Run(() => new WorkflowStore(database).Response("fast", directory, null));
            // The second agent must commit while the first agent is still waiting for HTTP.
            Contains(fast.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(), "workflow override directory");
        }
        finally
        {
            releaseResponse.TrySetResult(true);
            Task.WhenAll(server, slow, fast).WaitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        Contains(slow.GetAwaiter().GetResult(), "Continue after slow read.");
        Contains(new WorkflowStore(database).Resume("fast"), "workflow override directory");
    }

    private static void TestRemoteDirectoryListing()
    {
        var browserRoot = new Uri("https://github.com/DreigoUndead/Gotham/tree/gotham-console");
        var rawRoot = WorkflowFiles.NormalizeGithubRoot(browserRoot);
        if (rawRoot.AbsoluteUri != "https://raw.githubusercontent.com/DreigoUndead/Gotham/gotham-console")
            throw new Exception("GitHub tree root did not normalize to raw content.");
        if (WorkflowFiles.GithubDirectoryUri(browserRoot, "environments").AbsoluteUri
            != "https://api.github.com/repos/DreigoUndead/Gotham/contents/environments?ref=gotham-console")
            throw new Exception("GitHub tree root did not resolve environment options.");

        var projectRoot = WorkflowFiles.NormalizeGithubRoot(
            new Uri("https://github.com/owner/repo/tree/workflow/v2/.gotham/workflow/"));
        if (projectRoot.AbsoluteUri.TrimEnd('/')
            != "https://raw.githubusercontent.com/owner/repo/workflow/v2/.gotham/workflow")
            throw new Exception("GitHub tree root lost the revision or override path.");
        if (WorkflowFiles.NormalizeGithubRoot(rawRoot) != rawRoot)
            throw new Exception("Raw GitHub root changed during normalization.");
        Reject(() => WorkflowFiles.NormalizeGithubRoot(
            new Uri("https://github.com/owner/repo/blob/main/init.yaml")), "tree URL");

        var url = WorkflowFiles.GithubDirectoryUri(
            new Uri("https://raw.githubusercontent.com/owner/repo/refs/heads/workflow/v2"),
            "environments");
        Contains(url.AbsoluteUri, "https://api.github.com/repos/owner/repo/contents/environments?ref=workflow%2Fv2");
        var candidates = WorkflowFiles.GithubDirectoryCandidates(
            new Uri("https://raw.githubusercontent.com/owner/repo/refs/heads/workflow/v2/.gotham/workflow"))
            .Select(uri => uri.AbsoluteUri);
        if (!candidates.Contains("https://api.github.com/repos/owner/repo/contents/.gotham/workflow?ref=workflow%2Fv2"))
            throw new Exception("Remote override directory did not preserve the revision and path.");
        var names = WorkflowFiles.ParseDirectoryNames("""
            [{"type":"dir","name":"new-environment"},{"type":"file","name":"README.md"}]
            """);
        if (!names.SequenceEqual(["new-environment"]))
            throw new Exception("Remote directory options did not select directories.");
    }

    private static void TestAgentIdentity(string directory, string database)
    {
        var chatName = MezhsExecutionContext.ChatIdVariable;
        var parentName = MezhsExecutionContext.ParentExecutionIdVariable;
        var executionName = MezhsExecutionContext.ExecutionIdVariable;
        var previousChat = Environment.GetEnvironmentVariable(chatName);
        var previousParent = Environment.GetEnvironmentVariable(parentName);
        var previousExecution = Environment.GetEnvironmentVariable(executionName);
        try
        {
            Environment.SetEnvironmentVariable(chatName, "chat-one");
            Environment.SetEnvironmentVariable(parentName, "agent-one");
            Environment.SetEnvironmentVariable(executionName, "101");
            if (GothamApplication.ContextId != "chat-one")
                throw new Exception("Gotham did not use the chat ID.");
            new WorkflowStore(database).Start(GothamApplication.ContextId, directory);
            var pending = new WorkflowStore(database).Response(GothamApplication.ContextId, directory, null);
            Contains(pending, "workflow override directory");

            Environment.SetEnvironmentVariable(executionName, "102");
            if (GothamApplication.ContextId != "chat-one")
                throw new Exception("Shell command changed the Gotham context ID.");
            Environment.SetEnvironmentVariable(parentName, "agent-two");
            Environment.SetEnvironmentVariable(executionName, "103");
            if (GothamApplication.ContextId != "chat-one")
                throw new Exception("New agent execution changed the Gotham context ID.");
            if (new WorkflowStore(database).Resume(GothamApplication.ContextId) != pending)
                throw new Exception("New agent execution did not resume the pending instruction.");
            Contains(new WorkflowStore(database).Start(GothamApplication.ContextId, directory),
                "Do you really want to restart");
            if (new WorkflowStore(database).Response(GothamApplication.ContextId, "2", null) != pending)
                throw new Exception("Declining restart changed the pending instruction.");

            Environment.SetEnvironmentVariable(chatName, "chat-two");
            if (GothamApplication.ContextId != "chat-two")
                throw new Exception("Independent chat identity was not preserved.");
            Contains(new WorkflowStore(database).Start(GothamApplication.ContextId, directory),
                "Gotham repository root");
            Environment.SetEnvironmentVariable(chatName, "chat-one");
            if (new WorkflowStore(database).Resume(GothamApplication.ContextId) != pending)
                throw new Exception("Independent chat changed the original workflow.");

            Environment.SetEnvironmentVariable(chatName, null);
            if (GothamApplication.ContextId != "agent-two")
                throw new Exception("Missing chat ID did not fall back to the parent execution ID.");
            Environment.SetEnvironmentVariable(parentName, null);
            if (GothamApplication.ContextId != "103")
                throw new Exception("Missing parent ID did not fall back to the execution ID.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(chatName, previousChat);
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
