using System.Collections.ObjectModel;
using Mezhs.Agent.Policy;
using Mezhs.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Configuration;

public static class AgentOptions
{
    private static Config? _config;
    private static ConfigSource? _source;
    private static Config Config => _config ?? throw new InvalidOperationException("Agent configuration has not been initialized.");
    private static ConfigSource Source => _source ?? throw new InvalidOperationException("Agent configuration has not been initialized.");

    public static void Initialize(ConfigSource source, IReadOnlyCollection<string>? coreConnectionIds = null)
    {
        source = source with { Path = Path.GetFullPath(source.Path) };
        var candidate = YamlConfig.LoadOverridableYaml(source);
        candidate.ValidateKeys("server", "agentStorage", "workspace", "messages", "policies");
        candidate.GetSection("server")?.ValidateKeys("listen");

        var policies = ReadPolicies(candidate);
        if (coreConnectionIds is not null)
            foreach (var (id, policy) in policies)
                if (!coreConnectionIds.Contains(policy.ConnectionId, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"policies.{id}.connectionId references unknown connection '{policy.ConnectionId}'.");

        _source = source;
        _config = candidate;
    }

    public static string AgentStorage => YamlConfig.ResolvePath(Source, Config.GetMemberValue<string?>() ?? "data/agent.sqlite");
    public static DirectoryInfo Workspace
    {
        get
        {
            var directory = new DirectoryInfo(YamlConfig.ResolvePath(Source, Config.GetMemberValue<string?>() ?? "."));
            directory.Create();
            return directory;
        }
    }
    public static IReadOnlyDictionary<string, PolicySettings> Policies => ReadPolicies(Config);

    public static class Server
    {
        public static string Listen => Config.GetValue<string?>("server", "listen") ?? "http://127.0.0.1:5060";
    }

    private static IReadOnlyDictionary<string, PolicySettings> ReadPolicies(Config candidate)
    {
        var messages = candidate.GetSection("messages") ?? new Config("{}");
        var policies = new Dictionary<string, PolicySettings>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, section) in candidate.GetMapping("policies"))
        {
            var id = key.Trim();
            if (id.Length == 0)
                throw new InvalidOperationException("Agent policy id cannot be empty.");
            var effective = messages.Merge(section.GetSection("messages") ?? new Config("{}"));
            if (!policies.TryAdd(id, new PolicySettings(section.WithSection("messages", effective), id)))
                throw new InvalidOperationException($"Duplicate agent policy id '{id}'.");
        }
        if (policies.Count == 0)
            throw new InvalidOperationException("At least one agent policy must be configured.");
        return new ReadOnlyDictionary<string, PolicySettings>(policies);
    }
}

public class AgentRuntimeMessages(Config config)
{
    public virtual string Continue { get; } = Required(config.ValidateKeys("continue", "policyCorrection", "commandCorrection", "commandResults", "protocolIntro", "shellContext", "initial", "policyInstructions", "truncationNotice", "completionGuidance"), "continue");
    public virtual string PolicyCorrection { get; } = Required(config, "policyCorrection");
    public virtual string CommandCorrection { get; } = Required(config, "commandCorrection");
    public virtual string CommandResults { get; } = Required(config, "commandResults");
    public virtual string ProtocolIntro { get; } = Required(config, "protocolIntro");
    public virtual string ShellContext { get; } = Required(config, "shellContext");
    public virtual string Initial { get; } = Required(config, "initial");
    public virtual string PolicyInstructions { get; } = Required(config, "policyInstructions");
    public virtual string TruncationNotice { get; } = Required(config, "truncationNotice");
    public virtual string CompletionGuidance { get; } = Required(config, "completionGuidance");

    private static string Required(Config config, string key) =>
        config.GetValue<string?>(key) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException($"messages.{key} is required.");
}
