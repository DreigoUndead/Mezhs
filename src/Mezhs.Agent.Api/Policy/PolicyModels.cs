using System.Runtime.CompilerServices;
using Mezhs.Agent.Commands;
using Mezhs.Agent.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Policy;

public class PolicySettings(Config config, string id)
{
    public virtual string Name => NormalizeOptional(config.GetMemberValue<string?>()) ?? id;
    public virtual string ConnectionId => NormalizeOptional(config.GetMemberValue<string?>())
        ?? throw new InvalidOperationException($"policies.{id}.connectionId is required.");
    public virtual string? DefaultModel => NormalizeOptional(config.GetMemberValue<string?>());
    public virtual string Instructions => config.GetMemberValue<string?>()?.Trim() ?? string.Empty;
    public virtual PolicyCommandSettings Commands => new(config.GetMemberSection());
    public virtual PolicyEnvironmentSettings Environment => new(config.GetMemberSection());
    public virtual PolicyCompletionSettings Completion => new(config.GetMemberSection());
    public virtual PolicyLimitsSettings Limits => new(config.GetMemberSection());
    public virtual AgentRuntimeMessages Messages => new(config.GetMemberSection());

    internal PolicySettings WithInstructions(string instructions) =>
        new(config.WithValue(Config.MemberKey(nameof(Instructions)), instructions), id);

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class PolicyCommandSettings(Config config)
{
    public virtual IReadOnlyList<string> Allow => ReadCommands(config);
    public virtual IReadOnlyList<string> Deny => ReadCommands(config);

    internal static IReadOnlyList<string> ReadCommands(Config config, [CallerMemberName] string name = "") =>
        Array.AsReadOnly((config.GetMemberValue<List<string?>?>(name) ?? [])
            .Select(raw => Registry.TryGet(raw?.Trim() ?? string.Empty, out var command) && command.Behavior != CommandBehavior.Complete
                ? command.Name : throw new InvalidOperationException($"{name} contains unknown executable command '{raw}'."))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
}

public class PolicyEnvironmentSettings(Config config)
{
    public virtual IReadOnlyList<string> Allow => Array.AsReadOnly(
        (config.GetMemberValue<List<string?>?>() ?? []).Select(ValidateName)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());

    private static string ValidateName(string? raw)
    {
        var value = raw?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Contains('=') || value.Contains('\0'))
            throw new InvalidOperationException($"environment.allow contains invalid environment variable name '{raw}'.");
        if (value.StartsWith("MEZHS_", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"environment.allow cannot allow reserved MEZHS_ environment variable '{value}'.");
        return value;
    }
}

public class PolicyCompletionSettings(Config config)
{
    public virtual bool RequireDone => config.GetMemberValue<bool?>() ?? true;
    public virtual IReadOnlyList<string> RequiredSuccessfulCommands => PolicyCommandSettings.ReadCommands(config);
}

public class PolicyLimitsSettings(Config config)
{
    public virtual int CommandOutputLimit => config.GetMemberValue<int?>() ?? 0;
    public virtual int CommandOutputLimitStart => config.GetMemberValue<int?>() ?? 10;
    public virtual int CommandOutputLimitEnd => config.GetMemberValue<int?>() ?? 10;
    public virtual string? CommandOutputRegex => config.GetMemberValue<string?>();

    public virtual ushort CommandTimeoutSeconds
    {
        get
        {
            var value = config.GetMemberValue<ushort?>() ?? 60;
            return value > 0 ? value : throw new InvalidOperationException($"{nameof(CommandTimeoutSeconds)} must be positive.");
        }
    }
}
