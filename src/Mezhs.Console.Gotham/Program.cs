using Mezhs.Console;
using Mezhs.Console.Gotham;

return new GothamApplication().Run();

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

        [Command(Description = "Start the workflow or show its current pending instruction.")]
        public string Start() => Store.Start(ExecutionId,
            MezhsExecutionContext.Workspace ?? Environment.CurrentDirectory);

        [Command(Description = "Answer the current instruction. Select an option by number or provide the requested value. For Do, include the result description.")]
        public string Response(string response, string? result = null) =>
            Store.Response(ExecutionId, response, result);

        [Command(Description = "Run Gotham interpreter regression tests.")]
        public override string Test() => WorkflowTests.Run();
    }
}
