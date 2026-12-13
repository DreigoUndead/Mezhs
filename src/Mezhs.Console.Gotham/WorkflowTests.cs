namespace Mezhs.Console.Gotham;

internal static class WorkflowTests
{
    public static string Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "gotham-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var store = new WorkflowStore(Path.Combine(root, "workflow.sqlite"));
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
            Has(store.Response("main", "1", null), "known first");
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

            Write("read-ignore.yaml", """
                - Set: version
                  Value: previous
                - Read: never-created-version.txt
                  Set: version
                - Print: "After ignore: [version]"
                - End
                """);
            Has(Start("read-ignore", "read-ignore.yaml"), "2 - Ignore");
            Has(store.Resume("read-ignore"), "2 - Ignore");
            var ignoredRead = store.Response("read-ignore", "2", null);
            Has(ignoredRead, "After ignore: previous");
            Has(ignoredRead, "Execution ended.");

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
            Has(Start("failure-ignore", "failure.yaml"), "Recover");
            Has(store.Response("failure-ignore", "1", "recovered"), "2 - Ignore");
            Has(store.Response("failure-ignore", "2", null), "After");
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
            Has(store.Response("scope", "3", null), "Inner");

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

            Write("registered.yaml", """
                - Global:
                    - Do: Any
                      Fail:
                        - Read: recovery.txt
                        - Do: Recover from failure
                """);
            Write("recovery.txt", "Recovery guidance");
            Write("inherited.yaml", """
                - Execute: registered.yaml
                - Do: Task
                  Set: output
                - Print: "Result: [output]"
                """);
            Has(Start("inherited", "inherited.yaml"), "Task");
            Has(store.Response("inherited", "2", "failure"), "Recovery guidance");
            Has(store.Response("inherited", "2", "recovery failed"), "already active");
            Has(store.Response("inherited", "1", "recovered"), "Task");
            Has(store.Response("inherited", "1", "done"), "Result: done");

            Write("local-handler.yaml", """
                - Execute: registered.yaml
                - Do: Local task
                  Fail:
                    - Print: Local recovery
                """);
            Has(Start("local-handler", "local-handler.yaml"), "Local task");
            var localRecovery = store.Response("local-handler", "2", "failure");
            Has(localRecovery, "Local recovery");
            if (localRecovery.Contains("Recovery guidance", StringComparison.Ordinal))
                throw new InvalidOperationException("Local handler must take precedence.");

            Write("args.yaml", """
                - Global:
                    - Ask: Directory
                      Set: directory
                      Validate: ValidLocalDir
                    - Set: list
                    - Set: missing
                    - Set: empty
                - Set: forwarded
                  From: Globals
                  Exclude: [directory, environment]
                  Format: Arguments
                - Print: "[forwarded]"
                - Ask: Continue
                """);
            var arguments = new[] { "directory=" + root, "list=a b", "list=c=d", "missing", "empty[]" };
            var argsOutput = store.Start("arguments", Path.Combine(root, "args.yaml"), arguments);
            var invalidArgsOutput = store.Start("invalid-arguments", Path.Combine(root, "args.yaml"),
                ["directory=" + Path.Combine(root, "does-not-exist")]);
            Has(invalidArgsOutput, "Retry");
            Has(argsOutput, "\"list=a b\" \"list=c=d\"");
            Has(argsOutput, "\"missing\"");
            Has(argsOutput, "\"empty[]\"");
            Has(store.Start("arguments", Path.Combine(root, "args.yaml"), arguments), "Restart");
            Has(store.Response("arguments", "1", null), "\"list=a b\"");

            Write("read-once.yaml", """
                - Read: repeat.txt
                - Read: repeat.txt
                - Ask: Change document
                - Read: repeat.txt
                - Read: repeat.txt
                - Read: repeat.txt
                  Set: content
                - Print: "[content]"
                """);
            Write("repeat.txt", "Original document");
            var firstRead = Start("read-once", "read-once.yaml");
            if (firstRead.Split("Original document").Length != 2)
                throw new InvalidOperationException("Unchanged document must be printed once.");
            Write("repeat.txt", "Changed document");
            var secondRead = store.Response("read-once", "1", null);
            if (secondRead.Split("Changed document").Length != 3)
                throw new InvalidOperationException("Changed document and Read Set must both be available.");

            return "Gotham interpreter regression scenarios passed.";
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, true);
        }
    }
}
