using System.Text.Json;
using Mezhs.Agent.Commands;
using Mezhs.Agent.Models;
using Mezhs.Agent.Policy;
using Mezhs.Console.Executor;

namespace Mezhs.Agent.Services;

public sealed record AgentPrompt(string Content, string Origin);

public sealed class AgentPromptBuilder
{
    private const int MaxCommandResultCharacters = 16_000;

    public AgentPrompt BuildInitial(
        ExecutionRecord execution,
        PolicyContext policy,
        bool includePolicyInstructions)
    {
        var bootstrap = includePolicyInstructions ? BuildBootstrap(policy) : string.Empty;
        return new AgentPrompt(
            $"[MEŽS AGENT EXECUTION {execution.ExecutionId}]\n\n" +
            Format(policy.Settings.Messages.Initial.TrimEnd(), ("bootstrap", bootstrap), ("task", execution.Request)),
            OriginForExecution(execution));
    }

    public AgentPrompt BuildContinue(PolicyContext policy) =>
        new(WithCompletionGuidance(policy.Settings.Messages.Continue, policy), "agent-runtime");

    public AgentPrompt BuildPolicyCorrection(string error, PolicyContext policy) =>
        new(Format(policy.Settings.Messages.PolicyCorrection, ("error", error)), "agent-runtime");

    public AgentPrompt BuildCommandCorrection(string error, PolicyContext policy) =>
        new(Format(policy.Settings.Messages.CommandCorrection, ("error", error)), "agent-runtime");

    public AgentPrompt BuildCommandResults(
        IReadOnlyList<Result> results,
        PolicyContext policy)
    {
        var payload = results.Select(result =>
        {
            var item = new Dictionary<string, object?>
            {
                ["command"] = result.Name,
                ["executionId"] = result.ExecutionId,
                ["succeeded"] = result.Succeeded,
                ["exitCode"] = result.ExitCode,
                ["output"] = string.IsNullOrEmpty(result.Output) ? null : Truncate(result.Output, policy.Settings.Messages.TruncationNotice),
                ["error"] = string.IsNullOrWhiteSpace(result.Error) ? null : result.Error
            };
            if (result.FilteredLineCount is int filtered) item["filteredLineCount"] = filtered;
            if (result.AbbreviatedLineCount is int abbreviated) item["abbreviatedLineCount"] = abbreviated;
            if (result.SelectionWarning is not null) item["selectionWarning"] = result.SelectionWarning;
            if (result.ExecutionId is not null && (result.FilteredLineCount > 0 || result.AbbreviatedLineCount > 0))
                item["retrieveFullRecord"] = BuildRetrievalCommand(result.ExecutionId);
            return item;
        });
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        return new AgentPrompt(
            WithCompletionGuidance(
                Format(policy.Settings.Messages.CommandResults, ("continue", policy.Settings.Messages.Continue.TrimEnd()), ("json", json)),
                policy),
            "command-result");
    }

    private static string BuildRetrievalCommand(string id)
    {
        var path = typeof(ExecutorApplication).Assembly.Location;
        var quotedPath = OperatingSystem.IsWindows()
            ? "\"" + path + "\""
            : "'" + path.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        return $"<SH limit=\"0\" regex=\"\">dotnet {quotedPath} Get {id}" + "<" + "/SH>";
    }

    private string BuildBootstrap(PolicyContext policy)
    {
        var policyInstructions = string.IsNullOrWhiteSpace(policy.ModelInstructions)
            ? string.Empty
            : Format(policy.Settings.Messages.PolicyInstructions, ("instructions", policy.ModelInstructions.Replace("{OS}", HostOsName(), StringComparison.Ordinal)));
        var shellContext = ShellAllowed(policy)
            ? Format(policy.Settings.Messages.ShellContext, ("shell", HostShellDescription()), ("timeout", policy.Settings.Limits.CommandTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "\n\n"
            : string.Empty;
        return $"""
            {policyInstructions}{shellContext}{policy.Settings.Messages.ProtocolIntro}

            """;
    }

    private static bool ShellAllowed(PolicyContext policy)
    {
        var shell = Registry.Get(CommandBehavior.Shell).Name;
        return policy.Settings.Commands.Allow.Contains(shell, StringComparer.OrdinalIgnoreCase) &&
               !policy.Settings.Commands.Deny.Contains(shell, StringComparer.OrdinalIgnoreCase);
    }

    private static string HostOsName() =>
        OperatingSystem.IsWindows() ? "Windows" :
        OperatingSystem.IsLinux() ? "Linux" :
        OperatingSystem.IsMacOS() ? "macOS" : "Unknown OS";

    private static string HostShellDescription() =>
        OperatingSystem.IsWindows() ? "cmd.exe on Windows" : "/bin/sh on Unix-like systems";

    private static string OriginForExecution(ExecutionRecord execution) =>
        string.Equals(execution.Source, "manual", StringComparison.OrdinalIgnoreCase)
            ? "human"
            : execution.Source;

    private static string WithCompletionGuidance(
        string message,
        PolicyContext policy)
    {
        if (!policy.Settings.Completion.RequireDone)
            return message.TrimEnd();

        var done = Registry.Get(CommandBehavior.Complete);
        return message.TrimEnd() + "\n" + Format(policy.Settings.Messages.CompletionGuidance.TrimEnd(), ("done", done.Name));
    }

    private static string Truncate(string value, string notice) =>
        value.Length <= MaxCommandResultCharacters
            ? value
            : value[..MaxCommandResultCharacters] + "\n" + notice.TrimEnd();

    private static string Format(string template, params (string Name, string Value)[] values)
    {
        var replacements = values.ToDictionary(value => "{" + value.Name + "}", value => value.Value, StringComparer.Ordinal);
        var pattern = string.Join("|", replacements.Keys.Select(System.Text.RegularExpressions.Regex.Escape));
        return System.Text.RegularExpressions.Regex.Replace(template, pattern, match => replacements[match.Value]);
    }
}
