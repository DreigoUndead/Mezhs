using Mezhs.Agent.Commands;
using Mezhs.Agent.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Policy;

public sealed class PolicySettings
{
    private readonly Config _config;
    private readonly string _id;

    public PolicySettings(Config config, string id)
    {
        _config = config;
        _id = id;
        config.ValidateKeys("name", "connectionId", "defaultModel", "instructions", "commands", "environment", "completion", "limits", "messages");
        Name = config.GetValue<string>("name")?.Trim() is { Length: > 0 } name ? name : id;
        ConnectionId = config.GetValue<string>("connectionId")?.Trim() is { Length: > 0 } connectionId
            ? connectionId : throw new InvalidOperationException($"policies.{id}.connectionId is required.");
        DefaultModel = config.GetValue<string>("defaultModel")?.Trim() is { Length: > 0 } model ? model : null;
        Instructions = config.GetValue<string>("instructions")?.Trim() ?? string.Empty;
        Commands = new PolicyCommandSettings(config.GetSection("commands") ?? throw new InvalidOperationException($"policies.{id}.commands is required."));
        Environment = new PolicyEnvironmentSettings(config.GetSection("environment") ?? new Config("{}"));
        Completion = new PolicyCompletionSettings(config.GetSection("completion") ?? throw new InvalidOperationException($"policies.{id}.completion is required."));
        Limits = new PolicyLimitsSettings(config.GetSection("limits") ?? throw new InvalidOperationException($"policies.{id}.limits is required."));
        Messages = new AgentRuntimeMessages(config.GetSection("messages") ?? throw new InvalidOperationException($"policies.{id}.messages is required."));
    }

    internal PolicySettings WithInstructions(string instructions) => new(_config.WithValue("instructions", instructions), _id);

    public string Name { get; }
    public string ConnectionId { get; }
    public string? DefaultModel { get; }
    public string Instructions { get; }
    public PolicyCommandSettings Commands { get; }
    public PolicyEnvironmentSettings Environment { get; }
    public PolicyCompletionSettings Completion { get; }
    public PolicyLimitsSettings Limits { get; }
    public AgentRuntimeMessages Messages { get; }
}

public sealed class PolicyCommandSettings
{
    public PolicyCommandSettings(Config config)
    {
        config.ValidateKeys("allow", "deny");
        Allow = NormalizeCommandNames(config.GetValue<List<string>>("allow"), "commands.allow");
        Deny = NormalizeCommandNames(config.GetValue<List<string>>("deny"), "commands.deny");
    }
    public IReadOnlyList<string> Allow { get; }
    public IReadOnlyList<string> Deny { get; }

    internal static IReadOnlyList<string> NormalizeCommandNames(
        IEnumerable<string>? values,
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

public sealed class PolicyEnvironmentSettings
{
    public PolicyEnvironmentSettings(Config config)
    {
        config.ValidateKeys("allow");
        Allow = NormalizeEnvironmentNames(config.GetValue<List<string>>("allow"), "environment.allow");
    }
    public IReadOnlyList<string> Allow { get; }

    private static IReadOnlyList<string> NormalizeEnvironmentNames(
        IEnumerable<string>? values,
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

public sealed class PolicyCompletionSettings
{
    public PolicyCompletionSettings(Config config)
    {
        config.ValidateKeys("requireDone", "requiredSuccessfulCommands");
        if (config.Contains("requireDone") && config.GetValue<bool?>("requireDone") is null)
            throw new InvalidOperationException("completion.requireDone cannot be null.");
        RequireDone = config.GetValue<bool?>("requireDone") ?? true;
        RequiredSuccessfulCommands = PolicyCommandSettings.NormalizeCommandNames(config.GetValue<List<string>>("requiredSuccessfulCommands"), "completion.requiredSuccessfulCommands");
    }
    public bool RequireDone { get; }
    public IReadOnlyList<string> RequiredSuccessfulCommands { get; }
}

public sealed class PolicyLimitsSettings
{
    public PolicyLimitsSettings(Config config)
    {
        config.ValidateKeys("commandTimeoutSeconds");
        if (config.Contains("commandTimeoutSeconds") && config.GetValue<int?>("commandTimeoutSeconds") is null)
            throw new InvalidOperationException("limits.commandTimeoutSeconds cannot be null.");
        CommandTimeoutSeconds = config.GetValue<int?>("commandTimeoutSeconds") ?? 120;
        if (CommandTimeoutSeconds < 1)
            throw new InvalidOperationException("limits.commandTimeoutSeconds must be positive.");
    }
    public int CommandTimeoutSeconds { get; }
}
