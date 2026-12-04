# Design

## Structural changes

File: src/Mezhs.Api/Configuration/ConfigurationBase.cs

- Add: public abstract class ConfigurationBase // Shared YAML tree access.
- Add: protected ConfigurationBase(ConfigSource source) // Root source.
- Add: protected ConfigurationBase(ConfigSource source, YamlMappingNode node, string location) // Section view over memory.
- Add: protected ConfigSource Source { get; } // Source path and override mode.
- Add: protected string Location { get; } // Configuration error location.
- Add: protected void Refresh() // Load the root and merge overrides. Root constructors call this.
- Add: protected T? GetValue<T>(params string[] keys) // Traverse memory and convert the selected value.
- Add: protected void ValidateKeys() // Reject unknown mapping keys using declared configuration properties and camelCase names.
- Add: protected string ResolvePath(string path) // Resolve paths relative to the selected file.
- Add: protected static void Merge(YamlMappingNode target, YamlMappingNode overlay) // Reuse existing recursive merge.
- Add: protected static YamlMappingNode CloneMapping(YamlMappingNode node) // Detached tree; no mutable child nodes are shared.
- Move existing YamlConfig helpers: PersonalPath, EnsureOverride, ReadMapping, ContainsValues, Merge(YamlNode,YamlNode), TryIndexById, Id, Serialize. Preserve signatures and behavior except access needed by the base.

File: src/Mezhs.Api/Configuration/YamlConfig.cs

- Rem: public static class YamlConfig // Responsibilities move to ConfigurationBase.
- Rem: public sealed record LoadedYaml(YamlMappingNode Root, string Text) // No full document serialization between loading and access.

File: src/Mezhs.Api/Configuration/MezhsOptions.cs

- Mod: public sealed class MezhsOptions : ConfigurationBase // Root of mezhs.yaml.
- Add: public MezhsOptions(ConfigSource source) // Refresh and validate.
- Add: private void Validate() // Preserve existing Core validation.
- Mod: public int Version { get; }
- Mod: public ServerOptions Server { get; }
- Mod: public TransportOptions Transport { get; }
- Mod: public StorageOptions Storage { get; }
- Mod: public IReadOnlyList<ConnectionOptions> Connections { get; }
- Mod: public IReadOnlyDictionary<string, object?> Extensions { get; }
- Mod: public sealed class ServerOptions : ConfigurationBase // Shared server section.
- Add: public ServerOptions(ConfigSource source, YamlMappingNode node, string defaultListen) // Core or Agent default.
- Mod: public string Listen { get; }
- Mod: public sealed class TransportOptions : ConfigurationBase
- Add: internal TransportOptions(ConfigSource source, YamlMappingNode node)
- Mod: public string Type { get; }
- Mod: public int IdleMinutes { get; }
- Mod: public string ElectronDirectory { get; }
- Mod: public sealed class StorageOptions : ConfigurationBase
- Add: internal StorageOptions(ConfigSource source, YamlMappingNode node)
- Mod: public string Root { get; }
- Mod: public sealed class ConnectionOptions : ConfigurationBase
- Add: internal ConnectionOptions(ConfigSource source, YamlMappingNode node, string location)
- Mod: public string Id { get; }
- Mod: public string Name { get; }
- Mod: public string Integration { get; }
- Mod: public string? Workspace { get; }
- Mod: public string? DefaultModel { get; }
- Mod: public ConnectionLimitsOptions Limits { get; }
- Add: public sealed class ConnectionLimitsOptions : ConfigurationBase
- Add: internal ConnectionLimitsOptions(ConfigSource source, YamlMappingNode node, string location)
- Add: public int MaxParallel { get; }
- Add: public int MinInterval { get; }

File: src/Mezhs.Api/Configuration/MezhsConfigLoader.cs

- Rem: public static partial class MezhsConfigLoader // Root constructor replaces loader. Move required validation and normalization into Core configuration classes.

File: src/Mezhs.Agent.Api/Configuration/AgentOptions.cs

- Mod: public sealed class AgentOptions : ConfigurationBase // Root of agent.yaml.
- Add: public AgentOptions(ConfigSource source, IReadOnlyCollection<string>? coreConnectionIds = null) // Refresh and validate.
- Add: private void Validate(IReadOnlyCollection<string>? coreConnectionIds) // Preserve loopback, workspace and connection validation.
- Add: private IReadOnlyDictionary<string, PolicySettings> ReadPolicies() // Construct detached effective mappings and validate policy IDs.
- Mod: public int Version { get; }
- Mod: public ServerOptions Server { get; }
- Mod: public string AgentStorage { get; }
- Mod: public string Workspace { get; }
- Mod: public AgentRuntimeMessages Messages { get; }
- Mod: public IReadOnlyDictionary<string, PolicySettings> Policies { get; } // Typed configured policies, not compiled delegates.
- Rem: public Dictionary<string, object?> PolicyDefinitions { get; set; } // Remove duplicate representation.
- Rem: public sealed class AgentServerOptions // Reuse ServerOptions.
- Mod: public sealed class AgentRuntimeMessages : ConfigurationBase
- Add: internal AgentRuntimeMessages(ConfigSource source, YamlMappingNode node, string location)
- Mod: public string Continue { get; }
- Mod: public string PolicyCorrection { get; }
- Mod: public string CommandCorrection { get; }
- Mod: public string CommandResults { get; }
- Mod: public string ProtocolIntro { get; }
- Mod: public string ShellContext { get; }
- Add: public string Initial { get; }
- Add: public string PolicyInstructions { get; }
- Add: public string TruncationNotice { get; }
- Add: public string CompletionGuidance { get; }

File: src/Mezhs.Agent.Api/Configuration/AgentConfigLoader.cs

- Rem: public static class AgentConfigLoader // Root constructor replaces loader.

File: src/Mezhs.Agent.Api/Configuration/YamlModelMapper.cs

- Rem: public static class YamlModelMapper // Shared value access replaces full-model mapping.

File: src/Mezhs.Agent.Api/Configuration/InstructionTextLoader.cs

- Rem: public static class InstructionTextLoader // Replace with configuration root.

File: src/Mezhs.Agent.Api/Configuration/InstructionsConfiguration.cs

- Add: public sealed class InstructionsConfiguration : ConfigurationBase
- Add: public InstructionsConfiguration(ConfigSource source) // Refresh and validate texts.
- Add: public IReadOnlyDictionary<string,string> Texts { get; }
- Add: public static InstructionsConfiguration? ReadAdjacent(ConfigSource agentSource) // Preserve optional adjacent sidecar behavior.

File: src/Mezhs.Agent.Api/Policy/PolicyModels.cs

- Rem: public sealed class PolicyDefinition
- Rem: public sealed class PolicyCommandsDefinition
- Rem: public sealed class PolicyEnvironmentDefinition
- Rem: public sealed class PolicyCompletionDefinition
- Rem: public sealed class PolicyLimitsDefinition
- Mod: public sealed class PolicySettings : ConfigurationBase
- Add: internal PolicySettings(ConfigSource source, YamlMappingNode node, string id)
- Add: internal PolicySettings WithInstructions(string instructions) // Return detached effective settings.
- Mod: public string Name { get; }
- Mod: public string ConnectionId { get; }
- Mod: public string? DefaultModel { get; }
- Mod: public string Instructions { get; }
- Mod: public PolicyCommandSettings Commands { get; }
- Mod: public PolicyEnvironmentSettings Environment { get; }
- Mod: public PolicyCompletionSettings Completion { get; }
- Mod: public PolicyLimitsSettings Limits { get; }
- Mod: public AgentRuntimeMessages Messages { get; }
- Mod: public sealed class PolicyCommandSettings : ConfigurationBase
- Add: internal PolicyCommandSettings(ConfigSource source, YamlMappingNode node, string location)
- Mod: public IReadOnlyList<string> Allow { get; }
- Mod: public IReadOnlyList<string> Deny { get; }
- Mod: public sealed class PolicyEnvironmentSettings : ConfigurationBase
- Add: internal PolicyEnvironmentSettings(ConfigSource source, YamlMappingNode node, string location)
- Mod: public IReadOnlyList<string> Allow { get; }
- Mod: public sealed class PolicyCompletionSettings : ConfigurationBase
- Add: internal PolicyCompletionSettings(ConfigSource source, YamlMappingNode node, string location)
- Mod: public bool RequireDone { get; }
- Mod: public IReadOnlyList<string> RequiredSuccessfulCommands { get; }
- Mod: public sealed class PolicyLimitsSettings : ConfigurationBase
- Add: internal PolicyLimitsSettings(ConfigSource source, YamlMappingNode node, string location)
- Mod: public int CommandTimeoutSeconds { get; }
- Move existing command and environment normalization from PolicyDecoder into policy configuration sections. Share command normalization between Commands and Completion.

File: src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs

- Mod: public IReadOnlyDictionary<string, PolicyContext> DecodePolicies(IReadOnlyDictionary<string, PolicySettings> policies, IReadOnlyDictionary<string,string>? instructionTexts = null)
- Mod: private PolicyContext Compile(string id, PolicySettings settings, IReadOnlyDictionary<string,string>? instructionTexts)
- Rem: private static IReadOnlyList<string> NormalizeCommandNames(IEnumerable<string>? values, string path)
- Rem: private static IReadOnlyList<string> NormalizeEnvironmentNames(IEnumerable<string>? values, string path)
- Retain instruction expansion and enforcement compilation.

File: src/Mezhs.Agent.Api/Services/PolicyRegistry.cs

- Mod: public PolicyRegistry(AgentOptions options, InstructionsConfiguration? instructions)
- Add: private readonly IReadOnlyDictionary<string, PolicyContext> _policies
- Mod: public PolicyContext Get(string policyId)
- Mod: public IReadOnlyList<AgentPolicyView> GetViews()

File: src/Mezhs.Api/Program.cs

- Mod: top-level startup // Construct MezhsOptions.

File: src/Mezhs.Agent.Api/Program.cs

- Mod: top-level startup // Construct Core and Agent options, read adjacent instructions and compile policies before host startup.

File: src/Mezhs.Api/Services/IntegrationRegistry.cs

- Mod: private static IntegrationBase Create(ConnectionOptions configured, IIntegrationHost host, IReadOnlyDictionary<string,Type> registrations) // Pass independent IntegrationLimits values.

File: src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs

- Mod: public AgentPrompt BuildInitial(ExecutionRecord execution, PolicyContext policy, bool includePolicyInstructions)
- Mod: public AgentPrompt BuildPolicyCorrection(string error, PolicyContext policy)
- Mod: public AgentPrompt BuildCommandCorrection(string error, PolicyContext policy)
- Mod: public AgentPrompt BuildCommandResults(IReadOnlyList<Result> results, PolicyContext policy)
- Mod: private string BuildBootstrap(PolicyContext policy)
- Mod: private static string WithCompletionGuidance(string message, PolicyContext policy)
- Mod: private static string Truncate(string value, string notice)
- Mod: private static string Format(string template, params (string Name,string Value)[] values)

File: src/Mezhs.Agent.Api/Services/AgentWorker.cs

- Mod: private async Task<ReplyProcessing> ProcessReplyAsync(ExecutionRecord execution, PolicyContext policy, string replyMessageId, string replyContent, CancellationToken cancellationToken) // Reject missing error on rejected completion instead of passing null. No other behavior change.

File: agent.yaml

- Add: messages.initial
- Add: messages.policyInstructions
- Add: messages.truncationNotice
- Add: messages.completionGuidance

## Logical flow

ConfigPath -> root constructor -> Refresh -> merge overrides -> typed in-memory properties -> validation.

GetValue traverses the in-memory tree and converts the selected value. Nested constructors receive mapping nodes from GetValue. Missing optional values use existing defaults. Required values fail with a configuration location. Wrong node types and malformed scalar values fail visibly. Reuse YAML leaf conversion, not full-model deserialization.

Validate unknown mapping keys. Dynamic policy IDs, extension keys and instruction IDs retain their existing open mapping contracts. Preserve the existing instructions.yaml root behavior: require the texts mapping without rejecting unrelated root keys. Preserve explicit null behavior and existing validation for each field.

Core connection normalization stays in typed getters. Validate all sections and cross-connection constraints during construction. Construct IntegrationLimits at the integration boundary.

Global messages are a potentially incomplete defaults mapping. Validate required message values only after merging each policy override. Preserve rejection of wrong mapping types and unknown message keys. Build an effective mapping per policy. Merge global messages and policy overrides without mutation of the global messages tree. Keep effective policy mappings detached from subsequent root refreshes. WithInstructions returns a policy with expanded instruction text in its own mapping.

Compile action and completion delegates from the detached settings. Serialize effective public policy properties with existing camelCase YAML names. Verify snapshot parity, including expanded instructions, normalized names and effective messages. No mutable YAML nodes escape the configuration hierarchy. Exposed collections must not permit mutation of effective settings, including by downcast. Serialize only the existing effective policy fields and the four new message fields; exclude configuration paths, locations and raw YAML nodes.

Refresh is protected and called during root construction. No runtime reload endpoint, file watcher or dynamic service reconfiguration. Existing executions retain compiled policies. Restart recovery continues to resolve current registry settings.

Prompt composition uses nonrecursive substitution over the original template. The existing sequential replacement can replace tokens introduced by an earlier replacement; literal-token regression tests must distinguish the required behavior from that existing edge case. Preserve conditional bootstrap, shell context, truncation limit, prompt origins and DONE guidance. Four message keys replace the previous five-key proposal. A rejected completion without an error is an invariant violation. Preserve null and blank result normalization. PolicyDecoder and AgentWorker prose remain outside scope.

## Owner decisions

The owner accepted standalone configuration migration and requested the common configuration hierarchy. Removal of the missing-error fallback, class naming, protected Refresh and the detailed replacement inventory remain proposals pending approval of this revised design.

## Verification and documentation

File: tests/policy-decoder.ps1

- Mod: generated C# probe // Use root constructors and PolicyRegistry. Preserve policy assertions and add configuration, detached policy and prompt tests.

File: tests/mezhs.agent.test.yaml

- Add: four required message keys.

File: tests/agent-cancel-recovery.ps1, tests/agent-attachment-staging.ps1, tests/agent-store-migration.ps1, tests/Mezhs.ChatStore.TestApp/Program.cs

- Mod: existing configuration construction fixtures // Use temporary file-backed configurations. No production test-only constructors.

File: tests/Mezhs.Diagnostics.RemoteIpTestHost/Program.cs, tests/browser-limits-config.ps1

- Mod: loader calls and configuration fixtures // Use root constructors and preserve existing assertions.

File: tests/architecture.ps1, tests/agent-architecture.ps1

- Mod: configuration structure assertions // Verify shared base, separation of Agent and Core, loopback validation and removal of obsolete loaders and duplicate models.

File: .docs/architecture/core.md, .docs/architecture/agent.md, .docs/specifications/current/agent-runtime.md

- Mod: configuration and prompt contracts.

Run Release build, architecture probes, policy decoder, browser limits, store, attachment, recovery and Agent API tests. Verify standalone migration, base and override merge, required and unknown keys, optional sidecar, memory-only access, independent policies and effective snapshots. Include incomplete global message defaults completed by policy overrides, invalid effective messages, mutation attempts against exposed collections, and snapshot field-set comparison. Verify invalid policies fail before host startup. Verify prompt parity, raw task and JSON, literal placeholders and truncation boundary. Run isolated live Agent verification per project Testing override.

## Change summary

- Production files: 2 new, 5 removed, 11 modified.
- Remove 5 obsolete loader/mapper classes, LoadedYaml, AgentServerOptions and 5 duplicate policy definition classes.
- Add ConfigurationBase, InstructionsConfiguration and ConnectionLimitsOptions.
- Convert existing root and section properties to typed read-only configuration views.
- Add four prompt message properties and YAML keys.
- No new package, live reload service or separate template engine.
- Verification files: 10 modified. Documentation files: 3 modified.
- Independent PlanReview must validate the structural inventory and deletion opportunities before Development.
