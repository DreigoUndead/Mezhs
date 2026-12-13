using System.Globalization;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Mezhs.Agent.Policy;
using Mezhs.Agent.Configuration;
using Mezhs.Console.Executor;

namespace Mezhs.Agent.Commands;

public sealed class Shell(
    ExecutorService executor,
    string workspace)
{
    public async Task<Result> ExecuteAsync(
        ExecutionContext context,
        string commandText,
        IReadOnlyDictionary<string, string>? parameters,
        PolicyLimitsSettings limits,
        CancellationToken cancellationToken)
    {
        var definition = Registry.Get(CommandBehavior.Shell);
        if (string.IsNullOrWhiteSpace(commandText))
            return new Result(definition.Name, null, false, null, null, "Shell command body cannot be empty.");

        (int Timeout, int Limit, int Start, int End, Regex? Pattern) options;
        try
        {
            options = Resolve(parameters, limits);
        }
        catch (ArgumentException ex)
        {
            return new Result(definition.Name, null, false, null, null, ex.Message);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var environment = ExecutorEnvironment.SnapshotForChildExecution()
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in context.ParentExecution.Environment)
            environment[name] = value;

        environment[ExecutorEnvironment.ExecutionIdVariable] = context.ParentExecution.ExecutionId;
        environment[ExecutorEnvironment.CorrelationIdVariable] = context.ParentExecution.CorrelationId;
        environment[ExecutorEnvironment.SourceVariable] = context.ParentExecution.Source;
        environment[ExecutorEnvironment.WorkspaceVariable] = workspace;
        environment[ExecutorEnvironment.TriggerMessageIdVariable] = context.TriggerMessageId;
        environment[ExecutorEnvironment.CommandIndexVariable] = context.CommandIndex.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(context.ParentExecution.ChatId))
            environment[ExecutorEnvironment.ChatIdVariable] = context.ParentExecution.ChatId;

        int id;
        try
        {
            id = executor.Execute(commandText, workspace, options.Timeout, environment);
        }
        catch (Exception ex)
        {
            return new Result(definition.Name, null, false, null, null, ex.Message);
        }

        var execution = await executor.WaitAsync(id, cancellationToken);
        var result = new Result(
            definition.Name,
            execution.Id.ToString(CultureInfo.InvariantCulture),
            execution.Status == ExecutionStatus.Completed,
            execution.ExitCode,
            execution.Result,
            execution.Error);
        return SelectOutput(result, options.Limit, options.Start, options.End, options.Pattern, cancellationToken);
    }

    public static void ValidateDefaults(PolicyLimitsSettings limits) => _ = Resolve(null, limits);

    private static (int Timeout, int Limit, int Start, int End, Regex? Pattern) Resolve(
        IReadOnlyDictionary<string, string>? parameters, PolicyLimitsSettings limits)
    {
        var timeout = (int)limits.CommandTimeoutSeconds;
        var limit = limits.CommandOutputLimit;
        var start = limits.CommandOutputLimitStart;
        var end = limits.CommandOutputLimitEnd;
        var pattern = limits.CommandOutputRegex;
        var explicitStart = false;
        var explicitEnd = false;
        if (parameters is not null)
        {
            foreach (var (name, value) in parameters)
            {
                switch (name)
                {
                    case "timeout": timeout = ParseNumber(name, value, 1); break;
                    case "limit": limit = ParseNumber(name, value, 0); break;
                    case "limitStart": start = ParseNumber(name, value, 0); explicitStart = true; break;
                    case "limitEnd": end = ParseNumber(name, value, 0); explicitEnd = true; break;
                    case "regex": pattern = value; break;
                    default: throw new ArgumentException($"Unsupported SH parameter: {name}.");
                }
            }
        }
        if (timeout <= 0 || limit < 0 || start < 0 || end < 0)
            throw new ArgumentException("SH timeout must be positive and output counts must be nonnegative.");
        if (limit > 0)
        {
            var reserved = (explicitStart ? (long)start : 0) + (explicitEnd ? (long)end : 0);
            if (reserved > limit)
                throw new ArgumentException("Explicit SH preview counts exceed limit.");
            if (explicitStart && !explicitEnd) end = Math.Min(end, limit - start);
            else if (!explicitStart && explicitEnd) start = Math.Min(start, limit - end);
            else if (!explicitStart && !explicitEnd && (long)start + end > limit)
            {
                var startDefault = start;
                var endDefault = end;
                start = Math.Min(startDefault, limit - limit / 2);
                end = Math.Min(endDefault, limit / 2);
                start += Math.Min(startDefault - start, limit - start - end);
                end += Math.Min(endDefault - end, limit - start - end);
            }
        }
        Regex? regex = null;
        if (!string.IsNullOrEmpty(pattern))
        {
            if (pattern.Length > 2048)
                throw new ArgumentException("SH regex exceeds 2048 characters.");
            regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        return (timeout, limit, start, end, regex);
    }

    private static int ParseNumber(string name, string value, int minimum)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < minimum)
            throw new ArgumentException($"Invalid SH {name}: expected an integer of at least {minimum}.");
        return number;
    }

    private static Result SelectOutput(Result result, int limit, int start, int end, Regex? pattern, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(result.Output) || (pattern is null && limit == 0))
            return result;
        var lines = Regex.Split(result.Output, @"\r\n|\n|\r");
        var count = lines.Length;
        if (result.Output.EndsWith('\r') || result.Output.EndsWith('\n')) count--;
        var selected = new List<string>(count);
        var timer = Stopwatch.StartNew();
        try
        {
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (pattern is not null && timer.Elapsed >= TimeSpan.FromSeconds(1))
                    return result with { SelectionWarning = "SH regex evaluation exceeded the time budget; original output returned." };
                if (pattern is null || pattern.IsMatch(lines[i])) selected.Add(lines[i]);
                cancellationToken.ThrowIfCancellationRequested();
                if (pattern is not null && timer.Elapsed >= TimeSpan.FromSeconds(1))
                    return result with { SelectionWarning = "SH regex evaluation exceeded the time budget; original output returned." };
            }
        }
        catch (RegexMatchTimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return result with { SelectionWarning = "SH regex match timed out; original output returned." };
        }
        var filtered = count - selected.Count;
        var abbreviated = 0;
        if (limit > 0 && selected.Count > limit)
        {
            abbreviated = selected.Count - start - end;
            selected.RemoveRange(start, abbreviated);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (filtered == 0 && abbreviated == 0) return result;
        return result with
        {
            Output = string.Join(Environment.NewLine, selected),
            FilteredLineCount = filtered > 0 ? filtered : null,
            AbbreviatedLineCount = abbreviated > 0 ? abbreviated : null
        };
    }
}
