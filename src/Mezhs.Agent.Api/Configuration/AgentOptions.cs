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
        candidate.ValidateKeys("version", "server", "agentStorage", "workspace", "messages", "policies");
        candidate.GetSection("server")?.ValidateKeys("listen");

        var policies = ReadPolicies(candidate);
        if (coreConnectionIds is not null)
            foreach (var (id, policy) in policies)
                if (!coreConnectionIds.Contains(policy.ConnectionId, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"policies.{id}.connectionId references unknown connection '{policy.ConnectionId}'.");

        _source = source;
        _config = candidate;
    }

    public static int Version => Config.GetValue<int?>("version") ?? 1;
    public static string AgentStorage => YamlConfig.ResolvePath(Source, Config.GetValue<string?>("agentStorage") ?? "data/agent.sqlite");
    public static string Workspace => YamlConfig.ResolvePath(Source, Config.GetValue<string?>("workspace") ?? ".");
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

public sealed class AgentRuntimeMessages
{
    public AgentRuntimeMessages(Config config)
    {
        config.ValidateKeys("continue", "policyCorrection", "commandCorrection", "commandResults", "protocolIntro", "shellContext", "initial", "policyInstructions", "truncationNotice", "completionGuidance");
        Continue = Required(config, "continue");
        PolicyCorrection = Required(config, "policyCorrection");
        CommandCorrection = Required(config, "commandCorrection");
        CommandResults = Required(config, "commandResults");
        ProtocolIntro = Required(config, "protocolIntro");
        ShellContext = Required(config, "shellContext");
        Initial = Required(config, "initial");
        PolicyInstructions = Required(config, "policyInstructions");
        TruncationNotice = Required(config, "truncationNotice");
        CompletionGuidance = Required(config, "completionGuidance");
    }

    public string Continue { get; }
    public string PolicyCorrection { get; }
    public string CommandCorrection { get; }
    public string CommandResults { get; }
    public string ProtocolIntro { get; }
    public string ShellContext { get; }
    public string Initial { get; }
    public string PolicyInstructions { get; }
    public string TruncationNotice { get; }
    public string CompletionGuidance { get; }

    private static string Required(Config config, string key) =>
        config.GetValue<string?>(key) ?? throw new InvalidOperationException($"messages.{key} is required.");
}
