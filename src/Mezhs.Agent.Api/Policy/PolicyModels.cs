using Mezhs.Agent.Commands;
using Mezhs.Agent.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Policy;

public class PolicySettings(Config config, string id)
{
    private Config Config { get; } = config.ValidateKeys("name", "connectionId", "defaultModel", "instructions", "commands", "environment", "completion", "limits", "messages");
    private string Id { get; } = id;

    public virtual string Name { get; } = NormalizeOptional(config.GetValue<string?>("name")) ?? id;
    public virtual string ConnectionId { get; } = NormalizeOptional(config.GetValue<string?>("connectionId"))
        ?? throw new InvalidOperationException($"policies.{id}.connectionId is required.");
    public virtual string? DefaultModel { get; } = NormalizeOptional(config.GetValue<string?>("defaultModel"));
    public virtual string Instructions { get; } = config.GetValue<string?>("instructions")?.Trim() ?? string.Empty;
    public virtual PolicyCommandSettings Commands { get; } = new(config.GetSection("commands") ?? throw new InvalidOperationException($"policies.{id}.commands is required."));
    public virtual PolicyEnvironmentSettings Environment { get; } = new(config.GetSection("environment") ?? new Config("{}"));
    public virtual PolicyCompletionSettings Completion { get; } = new(config.GetSection("completion") ?? throw new InvalidOperationException($"policies.{id}.completion is required."));
    public virtual PolicyLimitsSettings Limits { get; } = new(config.GetSection("limits") ?? throw new InvalidOperationException($"policies.{id}.limits is required."));
    public virtual AgentRuntimeMessages Messages { get; } = new(config.GetSection("messages") ?? throw new InvalidOperationException($"policies.{id}.messages is required."));

    internal PolicySettings WithInstructions(string instructions) => new(Config.WithValue("instructions", instructions), Id);

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class PolicyCommandSettings(Config config)
{
    public virtual IReadOnlyList<string> Allow { get; } = NormalizeCommandNames(config.ValidateKeys("allow", "deny").GetValue<List<string?>?>("allow"), "commands.allow");
    public virtual IReadOnlyList<string> Deny { get; } = NormalizeCommandNames(config.GetValue<List<string?>?>("deny"), "commands.deny");

    internal static IReadOnlyList<string> NormalizeCommandNames(
        IEnumerable<string?>? values,
        string path)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in values ?? [])
        {
            var value = raw?.Trim().ToUpperInvariant() ?? string.Empty;
            if (!Registry.TryGet(value, out var definition) || definition.Behavior == CommandBehavior.Complete)
                throw new InvalidOperationException($"{path} contains unknown executable command '{raw}'.");
            if (seen.Add(value))
                result.Add(value);
        }
        return result.AsReadOnly();
    }
}

public class PolicyEnvironmentSettings(Config config)
{
    public virtual IReadOnlyList<string> Allow { get; } = NormalizeEnvironmentNames(config.ValidateKeys("allow").GetValue<List<string?>?>("allow"), "environment.allow");

    private static IReadOnlyList<string> NormalizeEnvironmentNames(
        IEnumerable<string?>? values,
        string path)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in values ?? [])
        {
            var value = raw?.Trim() ?? string.Empty;
            if (value.Length == 0 || value.Contains('=') || value.Contains('\0'))
                throw new InvalidOperationException($"{path} contains invalid environment variable name '{raw}'.");
            if (value.StartsWith("MEZHS_", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{path} cannot allow reserved MEZHS_ environment variable '{value}'.");
            if (seen.Add(value))
                result.Add(value);
        }
        return result.AsReadOnly();
    }
}

public class PolicyCompletionSettings(Config config)
{
    public virtual bool RequireDone { get; } = config.ValidateKeys("requireDone", "requiredSuccessfulCommands").GetValue<bool?>("requireDone") ?? true;
    public virtual IReadOnlyList<string> RequiredSuccessfulCommands { get; } = PolicyCommandSettings.NormalizeCommandNames(config.GetValue<List<string?>?>("requiredSuccessfulCommands"), "completion.requiredSuccessfulCommands");
}

public class PolicyLimitsSettings(Config config)
{
    public virtual int CommandTimeoutSeconds { get; } = Positive(config.ValidateKeys("commandTimeoutSeconds").GetValue<int?>("commandTimeoutSeconds") ?? 120);

    private static int Positive(int value) =>
        value > 0 ? value : throw new InvalidOperationException("limits.commandTimeoutSeconds must be positive.");
}
