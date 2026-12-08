using Mezhs.Console;
using Mezhs.Console.Gotham;

return args.Length == 0 && !MezhsExecutionContext.IsAvailable
    ? GothamApplication.RunInteractive()
    : new GothamApplication().Run();

namespace Mezhs.Console.Gotham
{
    internal sealed class GothamApplication : ConsoleApplication
    {
        internal static string ContextId => MezhsExecutionContext.ChatId
            ?? MezhsExecutionContext.ParentExecutionId
            ?? MezhsExecutionContext.ExecutionId
            ?? throw new InvalidOperationException("Gotham requires a MEŽS context ID.");

        private static WorkflowStore Store => new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mezhs", "gotham.sqlite"));

        internal static int RunInteractive()
        {
            var input = global::System.Console.In;
            var output = global::System.Console.Out;
            var id = Guid.NewGuid().ToString("N");
            var project = InteractiveWorkflow.SelectProject(Environment.CurrentDirectory, input, output);
            if (project is null)
                return 0;

            var entryPoint = InteractiveWorkflow.SelectEntryPoint(input, output);
            if (entryPoint is null)
                return 0;

            while (true)
            {
                try
                {
                    InteractiveWorkflow.Run(Store, id, project, input, output, entryPoint);
                    break;
                }
                catch (Exception ex)
                {
                    if (!InteractiveWorkflow.Retry(ex, input, output))
                        return 4;
                }
            }

            if (!global::System.Console.IsInputRedirected)
            {
                output.WriteLine("Press Enter to close.");
                input.ReadLine();
            }
            return 0;
        }

        [Command(Description = "Start a workflow at the specified relative entry point, or request restart confirmation.")]
        public string Start(string entryPoint = "init.yaml") => Store.Start(ContextId,
            MezhsExecutionContext.Workspace ?? Environment.CurrentDirectory, entryPoint: entryPoint);

        [Command(Description = "Show the current pending workflow instruction without requesting a restart.")]
        public string Resume() => Store.Resume(ContextId);

        [Command(Description = "Answer the current instruction. Select an option by number or provide the requested value. For Do, include the result description.")]
        public string Response(string response, string? result = null) =>
            Store.Response(ContextId, response, result);

        [Command(Description = "Run Gotham interpreter regression tests.")]
        public override string Test() => WorkflowTests.Run();
    }

    internal static class InteractiveWorkflow
    {
        internal static string? SelectProject(string workingDirectory, TextReader input, TextWriter output)
        {
            string? suggested = null;
            for (var directory = new DirectoryInfo(workingDirectory); directory is not null; directory = directory.Parent)
            {
                var git = Path.Combine(directory.FullName, ".git");
                if (Directory.Exists(git) || File.Exists(git))
                {
                    suggested = directory.FullName;
                    break;
                }
            }

            while (true)
            {
                output.Write(suggested is null
                    ? "Target project directory: "
                    : $"Target project directory [{suggested}]: ");
                output.Flush();
                var value = input.ReadLine();
                if (value is null)
                    return null;
                try
                {
                    var path = string.IsNullOrWhiteSpace(value) ? suggested : value.Trim();
                    if (path is null)
                        throw new ArgumentException("Enter the target project directory.");
                    var fullPath = Path.GetFullPath(path, workingDirectory);
                    using var entries = Directory.EnumerateFileSystemEntries(fullPath).GetEnumerator();
                    entries.MoveNext();
                    return fullPath;
                }
                catch (Exception ex)
                {
                    output.WriteLine($"ERROR: {ex.Message}");
                }
            }
        }

        internal static string? SelectEntryPoint(TextReader input, TextWriter output)
        {
            while (true)
            {
                output.Write("Workflow entry point [init.yaml]: ");
                output.Flush();
                var value = input.ReadLine();
                if (value is null)
                    return null;
                try
                {
                    return WorkflowFiles.NormalizeEntryPoint(value);
                }
                catch (ArgumentException ex)
                {
                    output.WriteLine($"ERROR: {ex.Message}");
                }
            }
        }

        internal static bool Retry(Exception error, TextReader input, TextWriter output)
        {
            output.WriteLine($"ERROR: {error.Message}");
            output.Write("Press Enter to retry, or end input to exit: ");
            output.Flush();
            return input.ReadLine() is not null;
        }

        internal static void Run(WorkflowStore store, string id, string project,
            TextReader input, TextWriter output, string entryPoint = "init.yaml")
        {
            output.WriteLine(store.ResumeOrStart(id, project, entryPoint));
            while (store.GetPending(id) is { } pending)
            {
                output.Write("Response: ");
                output.Flush();
                var response = input.ReadLine();
                if (response is null)
                    return;

                string? result = null;
                if (pending.RequiresResult)
                {
                    output.Write("Result: ");
                    output.Flush();
                    result = input.ReadLine();
                    if (result is null)
                        return;
                }

                try
                {
                    output.WriteLine(store.Response(id, response, result));
                }
                catch (Exception ex)
                {
                    output.WriteLine($"ERROR: {ex.Message}");
                    output.WriteLine(pending.Prompt);
                    for (var i = 0; i < pending.Options.Length; i++)
                        output.WriteLine($"{i + 1} - {pending.Options[i]}");
                }
            }
        }
    }
}
