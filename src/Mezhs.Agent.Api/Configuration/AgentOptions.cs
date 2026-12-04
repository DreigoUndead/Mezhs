using System.Collections.ObjectModel;
using Mezhs.Agent.Policy;
using Mezhs.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Configuration;

public static class AgentOptions
{
    private const int DefaultVersion = 1;
    private const string DefaultListen = "http://127.0.0.1:5060";
    private const string DefaultAgentStorage = "data/agent.sqlite";
    private const string DefaultWorkspace = ".";
    private static Config? _config;
    private static ConfigSource? _source;
    private static Config Config => _config ?? throw new InvalidOperationException("Agent configuration has not been initialized.");

    public static void Initialize(ConfigSource source, IReadOnlyCollection<string>? coreConnectionIds = null)
    {
        source = source with { Path = Path.GetFullPath(source.Path) };
        var candidate = YamlConfig.LoadOverridableYaml(source);
        Validate(candidate, source, coreConnectionIds);
        _source = source;
        _config = candidate;
    }

    public static int Version => Config.GetValue<int?>("version") ?? DefaultVersion;
    public static string AgentStorage => YamlConfig.ResolvePath(_source!, Config.GetValue<string>("agentStorage") ?? DefaultAgentStorage);
    public static string Workspace => YamlConfig.ResolvePath(_source!, Config.GetValue<string>("workspace") ?? DefaultWorkspace);
    public static IReadOnlyDictionary<string, PolicySettings> Policies => ReadPolicies(Config);

    public static class Server
    {
        public static string Listen => Config.GetValue<string>("server", "listen") ?? DefaultListen;
    }

    private static void Validate(Config candidate, ConfigSource source, IReadOnlyCollection<string>? coreConnectionIds)
    {
        foreach (var key in new[] { "connections", "transport", "storage", "extensions" })
            if (candidate.Contains(key))
                throw new InvalidOperationException($"agent.yaml cannot declare '{key}'; move Core configuration to mezhs.yaml.");
        candidate.ValidateKeys("version", "server", "agentStorage", "workspace", "messages", "policies");
        candidate.GetSection("server")?.ValidateKeys("listen");
        foreach (var keys in new string[][] { ["version"], ["server", "listen"], ["agentStorage"], ["workspace"] })
            if (candidate.Contains(keys) && candidate.GetValue<object>(keys) is null)
                throw new InvalidOperationException($"{string.Join(".", keys)} cannot be null.");
        var version = candidate.GetValue<int?>("version") ?? DefaultVersion;
        if (version != 1)
            throw new InvalidOperationException($"Unsupported Agent config version {version}.");
        if (!Uri.TryCreate(candidate.GetValue<string>("server", "listen") ?? DefaultListen, UriKind.Absolute, out var listen) || !listen.IsLoopback || (listen.Scheme != Uri.UriSchemeHttp && listen.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("server.listen must use a loopback address. Host-shell Agent API cannot be exposed directly to the network.");
        var storage = candidate.GetValue<string>("agentStorage") ?? DefaultAgentStorage;
        var workspace = candidate.GetValue<string>("workspace") ?? DefaultWorkspace;
        if (string.IsNullOrWhiteSpace(storage) || string.IsNullOrWhiteSpace(workspace))
            throw new InvalidOperationException("agentStorage and workspace are required.");
        _ = YamlConfig.ResolvePath(source, storage);
        var directory = YamlConfig.ResolvePath(source, workspace);
        if (!Directory.Exists(directory))
            throw new InvalidOperationException($"workspace directory '{directory}' does not exist.");
        foreach (var (id, policy) in ReadPolicies(candidate))
            if (coreConnectionIds is not null && !coreConnectionIds.Contains(policy.ConnectionId, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"policies.{id}.connectionId references unknown connection '{policy.ConnectionId}'.");
    }

    private static IReadOnlyDictionary<string, PolicySettings> ReadPolicies(Config candidate)
    {
        var messages = candidate.GetSection("messages") ?? new Config("{}");
        messages.ValidateKeys("continue", "policyCorrection", "commandCorrection", "commandResults", "protocolIntro", "shellContext", "initial", "policyInstructions", "truncationNotice", "completionGuidance");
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
        Continue = Required("continue");
        PolicyCorrection = Required("policyCorrection");
        CommandCorrection = Required("commandCorrection");
        CommandResults = Required("commandResults");
        ProtocolIntro = Required("protocolIntro");
        ShellContext = Required("shellContext");
        Initial = Required("initial");
        PolicyInstructions = Required("policyInstructions");
        TruncationNotice = Required("truncationNotice");
        CompletionGuidance = Required("completionGuidance");

        string Required(string key) => config.GetValue<string>(key) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException($"messages.{key} is required.");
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
}
