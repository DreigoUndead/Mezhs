using Mezhs.Console;
using Mezhs.Console.Gotham;

return args.Length == 0 && !MezhsExecutionContext.IsAvailable
    ? GothamApplication.RunInteractive()
    : new GothamApplication().Run();

namespace Mezhs.Console.Gotham
{
    internal sealed class GothamApplication : ConsoleApplication
    {
        internal static string ExecutionId => MezhsExecutionContext.ParentExecutionId
            ?? MezhsExecutionContext.ExecutionId
            ?? throw new InvalidOperationException("Gotham requires a MEŽS execution ID.");

        private static WorkflowStore Store => new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mezhs", "gotham.sqlite"));

        internal static int RunInteractive()
        {
            var exitCode = 0;
            try
            {
                InteractiveWorkflow.Run(Store, Guid.NewGuid().ToString("N"),
                    Environment.CurrentDirectory, global::System.Console.In, global::System.Console.Out);
            }
            catch (Exception ex)
            {
                global::System.Console.Error.WriteLine($"ERROR: {ex.Message}");
                exitCode = 4;
            }

            if (!global::System.Console.IsInputRedirected)
            {
                global::System.Console.WriteLine("Press Enter to close.");
                global::System.Console.ReadLine();
            }
            return exitCode;
        }

        [Command(Description = "Start the workflow or show its current pending instruction.")]
        public string Start() => Store.Start(ExecutionId,
            MezhsExecutionContext.Workspace ?? Environment.CurrentDirectory);

        [Command(Description = "Answer the current instruction. Select an option by number or provide the requested value. For Do, include the result description.")]
        public string Response(string response, string? result = null) =>
            Store.Response(ExecutionId, response, result);

        [Command(Description = "Run Gotham interpreter regression tests.")]
        public override string Test() => WorkflowTests.Run();
    }

    internal static class InteractiveWorkflow
    {
        internal static void Run(WorkflowStore store, string id, string project,
            TextReader input, TextWriter output)
        {
            output.WriteLine(store.Start(id, project, interactive: true));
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
                catch (ArgumentException ex)
                {
                    output.WriteLine($"ERROR: {ex.Message}");
                }
            }
        }
    }
}
