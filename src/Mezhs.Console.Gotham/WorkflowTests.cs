namespace Mezhs.Console.Gotham;

internal static class WorkflowTests
{
    private sealed class InteractiveInput(Func<string> readLine) : TextReader
    {
        public override string ReadLine() => readLine();
    }

    public static string Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "gotham-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var databasePath = Path.Combine(root, "workflow.sqlite");
            var store = new WorkflowStore(databasePath);
            void Write(string name, string contents)
            {
                var path = Path.Combine(root, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, contents);
            }
            string Start(string id, string path) => store.Start(id, Path.Combine(root, path));
            void Has(string output, string expected)
            {
                if (!output.Contains(expected, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Expected '{expected}' in '{output}'.");
            }

            Write("global.yaml", """
                - Global:
                    - Set: shared
                - If: "IsSet(shared)"
                  No:
                    - Ask: Establish shared
                      Set: shared
                """);
            Write("main.yaml", """
                - Execute: global.yaml
                - Execute: global.yaml
                - Set: value
                  Value: null
                - If: "IsSet(value)"
                  Yes:
                    - If: "value = null"
                      Yes:
                        - Print: Native null
                - Set: value
                  Value: ""
                - If: "value != null"
                  Yes:
                    - Print: Empty is not null
                - Ask: Choose
                  Set: decision
                  Options: [first, second]
                - Print: "[shared] [decision]"
                - Do: Work
                - End
                """);
            Has(Start("main", "main.yaml"), "Establish shared");
            Has(store.Response("main", "known", null), "Native null");
            Has(store.Resume("main"), "Empty is not null");
            var choosePrompt = string.Join(Environment.NewLine, "Choose", "1 - first", "2 - second");
            if (store.Resume("main", includePreviousOutput: false) != choosePrompt)
                throw new InvalidOperationException("Compact Resume should show only the pending question.");
            Has(store.Response("main", "1", null), "known first");
            var doPrompt = store.Resume("main", includePreviousOutput: false);
            Has(doPrompt, "Result description required.");
            Has(doPrompt, "2 - Fail");
            try
            {
                store.Response("main", "1", null);
                throw new InvalidOperationException("A Do response without a result should fail.");
            }
            catch (ArgumentException) { }
            if (store.Resume("main", includePreviousOutput: false) != doPrompt)
                throw new InvalidOperationException("Rejecting a response should preserve the prompt.");
            Has(store.StepBack("main", 2), "Choose");
            Has(store.Response("main", "2", null), "known second");
            Has(store.Response("main", "2", "failed"), "Work");
            Has(store.Response("main", "1", "done"), "Execution ended.");

            Write("child.yaml", """
                - Set: result
                  Value: [a, b]
                - Return: result
                """);
            Write("return.yaml", """
                - Execute: child.yaml
                  Set: returned
                - Print: "[returned]"
                - Ask: Suspended
                """);
            Has(Start("return", "return.yaml"), "a, b");
            Write("external.yaml", """
                - Ask: Nested procedure
                """);
            Has(store.Execute("return", "external.yaml"), "Nested procedure");
            Has(store.Response("return", "1", null), "Suspended");

            Write("first/value.txt", "first");
            Write("last/value.txt", "last");
            Write("paths.yaml", """
                - Set: roots
                  Value: [first, last]
                - Read: "[roots]/value.txt"
                - Read: first/../first/value.txt
                - End
                """);
            Has(Start("paths", "paths.yaml"), "last");
            Has(store.Resume("paths"), "first");

            Write("version.txt", "1.1.0\r\n");
            Write("project-version.txt", "1.1.0\n");
            Write("read-set.yaml", """
                - Read: version.txt
                  Set: gothamVersion
                - Read: project-version.txt
                  Set: projectVersion
                - If: "gothamVersion = [projectVersion]"
                  Yes:
                    - Print: Versions match
                  No:
                    - Print: Versions differ
                - End
                """);
            var readResult = Start("read-set", "read-set.yaml");
            Has(readResult, "Versions match");
            if (readResult.Contains("1.1.0", StringComparison.Ordinal))
                throw new InvalidOperationException("Read with Set must not print file content.");

            Write("project-version.txt", "1.0.0\n");
            Has(Start("read-set-different", "read-set.yaml"), "Versions differ");

            Write("read-set-retry.yaml", """
                - Read: missing-version.txt
                  Set: version
                - Print: "[version]"
                - End
                """);
            Has(Start("read-set-retry", "read-set-retry.yaml"), "Retry");
            Write("missing-version.txt", "recovered-version\n");
            Has(store.Response("read-set-retry", "1", null), "recovered-version");

            Write("missing.yaml", """
                - Global:
                    - Ask: Custom question
                      Set: declared
                      Default: good
                - Print: "[declared]"
                - Print: "[missing]"
                - End
                """);
            Has(Start("missing", "missing.yaml"), "Custom question");
            Has(store.Response("missing", "", null), "good");
            Has(store.Resume("missing"), "Set value for workflow variable missing");
            Has(store.Response("missing", "filled", null), "filled");

            Write("failure.yaml", """
                - Global:
                    - Execute: Any
                      Fail:
                        - Do: Recover
                - Execute: absent.yaml
                - Print: After
                """);
            Has(Start("failure", "failure.yaml"), "Recover");
            Has(store.Response("failure", "1", "recovered"), "Retry");
            Write("absent.yaml", "- Print: Found");
            Has(store.Response("failure", "1", null), "After");

            Write("validator.yaml", """
                - Ask: Directory
                  Set: directory
                  Validate: ValidLocalDir
                - Print: "[directory]"
                """);
            Has(Start("validator", "validator.yaml"), "Directory");
            try
            {
                store.Response("validator", Path.Combine(root, "does-not-exist"), null);
                throw new InvalidOperationException("Validation should have failed.");
            }
            catch (DirectoryNotFoundException) { }
            Has(store.Resume("validator"), "Directory");
            Has(store.Response("validator", root, null), "Execution ended.");

            Write("scoped.yaml", """
                - Global:
                    - Ask: Any
                      Unknown:
                        - Print: Outer
                - Execute: handler.yaml
                - Ask: Outer question
                """);
            Write("handler.yaml", """
                - Global:
                    - Ask: Any
                      Unknown:
                        - Print: Inner
                - Ask: Inner question
                """);
            Has(Start("scope", "scoped.yaml"), "Inner question");
            Has(store.Response("scope", "3", null), "Inner");
            Has(store.Response("scope", "3", null), "Outer");

            Write("rewind.yaml", """
                - Global:
                    - Set: scoped
                - Set: scoped
                  Value: before
                - Set: scoped
                  Value: after
                - Ask: Checkpoint
                """);
            Has(Start("rewind", "rewind.yaml"), "Checkpoint");
            Has(store.StepBack("rewind"), "Restored instruction: Set scoped");
            Has(store.Response("rewind", "1", null), "Checkpoint");
            Has(store.Start("rewind", Path.Combine(root, "paths.yaml")), "Restart");
            Has(store.Response("rewind", "2", null), "Checkpoint");

            Write("local.yaml", """
                - Set: local
                  Value: parent
                - Execute: local-child.yaml
                - Print: "[local]"
                """);
            Write("local-child.yaml", """
                - Set: local
                  Value: child
                - Return
                """);
            Has(Start("local", "local.yaml"), "parent");

            Write("shared-session.yaml", """
                - Ask: Approve the plan?
                  Set: plan
                  Options: [Approve plan, Reject plan]
                - Ask: Publish the result?
                  Set: publish
                  Options: [Publish result, Hold result]
                - Print: "plan=[plan], publish=[publish]"
                """);
            var sessionId = Guid.NewGuid();
            var sessionKey = GothamApplication.SessionKey(sessionId);
            Start(sessionKey, "shared-session.yaml");
            var secondTerminal = new WorkflowStore(databasePath);
            using var terminalOutput = new StringWriter();
            var answers = new Queue<Func<string>>([
                () => sessionId.ToString("N"),
                () =>
                {
                    Has(terminalOutput.ToString(), "Approve the plan?");
                    Has(secondTerminal.Response(sessionKey, "2", null), "Publish the result?");
                    return "1";
                },
                () =>
                {
                    var refreshed = terminalOutput.ToString();
                    Has(refreshed, "The workflow changed since this prompt was displayed.");
                    Has(refreshed, "Publish the result?");
                    Has(secondTerminal.Resume(sessionKey, includePreviousOutput: false), "Publish the result?");
                    return "2";
                }
            ]);
            using var terminalInput = new InteractiveInput(() => answers.Dequeue()());
            GothamApplication.RunInteractive(store, terminalInput, terminalOutput);
            Has(terminalOutput.ToString(), "plan=Reject plan, publish=Hold result");

            return "Gotham interpreter regression scenarios passed.";
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, true);
        }
    }
}
