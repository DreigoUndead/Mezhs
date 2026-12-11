using Mezhs.Console;
using Mezhs.Console.Gotham;

return args.Length == 0
    ? GothamApplication.RunInteractive()
    : new GothamApplication().Run();

namespace Mezhs.Console.Gotham
{
    internal sealed class GothamApplication : ConsoleApplication
    {
        // Keep existing MEŽS and directory keys for callers without an explicit session ID.
        private static string ContextId(string? sessionId) => sessionId is not null
            ? SessionKey(sessionId)
            : MezhsExecutionContext.ChatId
                ?? MezhsExecutionContext.ParentExecutionId
                ?? MezhsExecutionContext.ExecutionId
                ?? "standalone:" + Path.GetFullPath(Environment.CurrentDirectory);

        private static string SessionKey(string sessionId) => Guid.TryParseExact(sessionId, "N", out var id)
            ? SessionKey(id)
            : throw new ArgumentException("Enter the 32-character Gotham session ID.");

        internal static string SessionKey(Guid id) => $"standalone-session:{id:N}";

        private static WorkflowStore Store => new(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mezhs", "gotham.sqlite"));

        [Command(Description = "Start the specified YAML file, relative to the current directory or absolute.")]
        public string Start(string filePath, string? sessionId = null) =>
            Store.Start(ContextId(sessionId), filePath);

        [Command(Description = "Redisplay the pending instruction. Set includePreviousOutput to see the last full output.")]
        public string Resume(string? sessionId = null, bool? includePreviousOutput = null) =>
            Store.Resume(ContextId(sessionId), includePreviousOutput ?? (sessionId is null));

        [Command(Description = "Respond with an option number or value. For Do include a result description.")]
        public string Response(string? response, string? result = null, string? sessionId = null) =>
            Store.Response(ContextId(sessionId), response, result);

        [Command(Description = "Restore the state before an earlier instruction. Does not undo external actions.")]
        public string StepBack(int count = 1, string? sessionId = null) =>
            Store.StepBack(ContextId(sessionId), count);

        [Command(Description = "Execute a YAML procedure and resume the suspended instruction when it returns.")]
        public string Execute(string filePath, string? sessionId = null) =>
            Store.Execute(ContextId(sessionId), filePath);

        [Command(Description = "Run interpreter regression tests.")]
        public override string Test() => WorkflowTests.Run();

        internal static int RunInteractive() =>
            RunInteractive(Store, global::System.Console.In, global::System.Console.Out);

        internal static int RunInteractive(WorkflowStore store, TextReader input, TextWriter output)
        {
            if (OpenInteractiveSession(store, input, output) is not { } session)
                return 0;

            var (id, current) = session;
            while (true)
            {
                output.WriteLine(current.Output);
                if (current.Pending is not { } pending)
                    return 0;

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
                try { current = store.RespondToSession(id, response, result, current.StateToken); }
                catch (Exception ex)
                {
                    output.WriteLine($"ERROR: {ex.Message}");
                    current = store.ResumeSession(id);
                }
            }
        }

        private static (string Id, WorkflowView View)? OpenInteractiveSession(
            WorkflowStore store, TextReader input, TextWriter output)
        {
            while (true)
            {
                output.Write("Initial YAML file or session ID to resume: ");
                output.Flush();
                var entry = input.ReadLine();
                if (entry is null)
                    return null;

                try
                {
                    if (Guid.TryParseExact(entry.Trim(), "N", out var sessionId))
                    {
                        var id = SessionKey(sessionId);
                        return (id, store.ResumeSession(id));
                    }

                    var newSessionId = Guid.NewGuid();
                    var newId = SessionKey(newSessionId);
                    var started = store.StartSession(newId, entry);
                    output.WriteLine($"Session ID: {newSessionId:N}");
                    return (newId, started);
                }
                catch (Exception ex) { output.WriteLine($"ERROR: {ex.Message}"); }
            }
        }
    }
}
