using Mezhs.Console;
using Mezhs.Console.Gotham;

return args.Length == 0
    ? GothamApplication.RunInteractive()
    : new GothamApplication().Run();

namespace Mezhs.Console.Gotham
{
    internal sealed class GothamApplication : ConsoleApplication
    {
        // Context identifies a session, not a workflow variable or project.
        private static string ContextId => MezhsExecutionContext.ChatId
            ?? MezhsExecutionContext.ParentExecutionId
            ?? MezhsExecutionContext.ExecutionId
            ?? "standalone:" + Path.GetFullPath(Environment.CurrentDirectory);

        private static WorkflowStore Store => new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mezhs", "gotham.sqlite"));

        private static string RunCommand(Func<string> action)
        {
            try { return action(); }
            catch (Exception ex) { return $"ERROR: {ex.Message}"; }
        }

        [Command(Description = "Start the specified YAML file, relative to the current directory or absolute.")]
        public string Start(string filePath, params string[] variables) =>
            RunCommand(() => Store.Start(ContextId, filePath, variables));

        [Command(Description = "Redisplay the pending instruction.")]
        public string Resume() => RunCommand(() => Store.Resume(ContextId));

        [Command(Description = "Respond with an option number or value. For Do include a result description.")]
        public string Response(string? response, string? result = null) =>
            RunCommand(() => Store.Response(ContextId, response, result));

        [Command(Description = "Restore the state before an earlier instruction. Does not undo external actions.")]
        public string StepBack(int count = 1) => RunCommand(() => Store.StepBack(ContextId, count));

        [Command(Description = "Execute a YAML procedure and resume the suspended instruction when it returns.")]
        public string Execute(string filePath) => RunCommand(() => Store.Execute(ContextId, filePath));

        [Command(Description = "Run interpreter regression tests.")]
        public override string Test() => WorkflowTests.Run();

        internal static int RunInteractive()
        {
            var input = global::System.Console.In;
            var output = global::System.Console.Out;
            var id = Guid.NewGuid().ToString("N");
            var store = Store;
            while (true)
            {
                output.Write("Initial YAML file: ");
                output.Flush();
                var path = input.ReadLine();
                if (path is null)
                    return 0;
                try
                {
                    output.WriteLine(store.Start(id, path));
                    break;
                }
                catch (Exception ex) { output.WriteLine($"ERROR: {ex.Message}"); }
            }

            while (store.GetPending(id) is { } pending)
            {
                output.Write("Response: ");
                output.Flush();
                var response = input.ReadLine();
                if (response is null)
                    return 0;
                string? result = null;
                if (pending.RequiresResult)
                {
                    output.Write("Result: ");
                    output.Flush();
                    result = input.ReadLine();
                    if (result is null)
                        return 0;
                }
                try { output.WriteLine(store.Response(id, response, result)); }
                catch (Exception ex)
                {
                    output.WriteLine($"ERROR: {ex.Message}");
                    output.WriteLine(store.Resume(id));
                }
            }
            return 0;
        }
    }
}
