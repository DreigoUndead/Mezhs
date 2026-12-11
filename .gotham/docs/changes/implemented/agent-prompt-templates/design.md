# Design

## Structural changes

File: src/Mezhs.Api/Configuration/Configuration.cs

- Add: public sealed class Configuration // Immutable YAML content container. No file access.
- Add: private YamlMappingNode Root { get; } // Immutable root mapping.
- Add: public Configuration(string yaml) // Parse YAML content, not a path.
- Add: private Configuration(YamlMappingNode root) // Internal child view over immutable memory.
- Add: public T? GetValue<T>(params string[] keys) // Convert a value at the selected path.
- Add: public static string MemberKey(string name) // Lowercase initial character.
- Add: public T? GetMemberValue<T>([CallerMemberName] string name = "") // Use member key.
- Add: public Configuration GetMemberSection([CallerMemberName] string name = "") // Empty mapping when missing or null.
- Add: public bool Contains(params string[] keys) // Distinguish absent keys from explicit null where required.
- Add: public Configuration? GetSection(params string[] keys) // Mapping section; no serialization or parsing.
- Add: public IReadOnlyList<Configuration> GetSections(params string[] keys) // Sequence of mapping sections; missing or null returns an empty list.
- Add: public IReadOnlyDictionary<string, Configuration> GetMapping(params string[] keys) // Dynamic mapping of sections.
- Add: public Configuration Merge(Configuration overlay) // Return an independent merged configuration.
- Add: public Configuration WithSection(string key, Configuration section) // Replace one section in an independent configuration.
- Add: public Configuration WithValue(string key, string value) // Replace one scalar in an independent configuration.
- Add: private YamlNode? FindNode(params string[] keys) // Shared traversal.
- Add: private static YamlMappingNode Parse(string yaml) // Validate one mapping document.
- Add: private static YamlNode Clone(YamlNode node) // Copy data before a modifying operation.
- Move: Merge(YamlMappingNode,YamlMappingNode), Merge(YamlNode,YamlNode), TryIndexById, Id and Serialize from YamlConfig. Keep them private. Reuse existing merge behavior. Serialize only selected values when necessary for conversion.

File: src/Mezhs.Api/Configuration/YamlConfig.cs

- Retain: public static class YamlConfig // Shared file loading and override management.
- Mod: public static Configuration LoadOverridableYaml(ConfigSource source) // Read content and merge through Configuration.
- Add: public static string ResolvePath(ConfigSource source, string path) // Shared relative path resolution.
- Rem: private static YamlMappingNode ReadMapping(string path) // Configuration parses content; preserve missing-file diagnostics in the loader.
- Rem: public sealed record LoadedYaml(YamlMappingNode Root, string Text) // No duplicate representation.
- Retain: PersonalPath, EnsureOverride and ContainsValues.

File: src/Mezhs.Api/Configuration/MezhsOptions.cs

- Mod: public static class MezhsOptions // Root of mezhs.yaml.
- Add: private static Configuration Config { get; set; } // Explicitly initialized before startup.
- Add: public static void Initialize(ConfigSource source) // Explicit startup initialization and validation.
- Mod: public static void Initialize(ConfigSource source) // Load YAML only.
- Rem: public static int Version { get; } // Unused configuration key.
- Mod: public static IReadOnlyList<ConnectionOptions> Connections { get; }
- Mod: public static IReadOnlyDictionary<string, object?> Extensions { get; }
- Rem: public ServerOptions Server, public TransportOptions Transport, public StorageOptions Storage // Replace with nested static sections.
- Rem: top-level ServerOptions, TransportOptions and StorageOptions classes.
- Add: public static class Server { public static string Listen { get; } }
- Add: public static class Transport { public static ushort IdleMinutes { get; } public static string ElectronDirectory { get; } }
- Add: public static class Storage { public static string Root { get; } }
- Mod: public class ConnectionOptions(Configuration config) // Independent configuration section.
- Mod: public virtual string Id { get; }
- Mod: public virtual string Name { get; }
- Mod: public virtual string Integration { get; }
- Mod: public virtual string? Workspace { get; }
- Mod: public virtual string? DefaultModel { get; }
- Mod: public virtual ConnectionLimitsOptions Limits { get; }
- Add: public class ConnectionLimitsOptions(Configuration config)
- Add: public virtual int MaxParallel { get; }
- Add: public virtual int MinInterval { get; }
- Move: existing Core normalization and validation helpers from MezhsConfigLoader to the root and connection classes.

File: src/Mezhs.Api/Configuration/MezhsConfigLoader.cs

- Rem: public static partial class MezhsConfigLoader // Static root replaces the separate typed loader.

File: src/Mezhs.Agent.Api/Configuration/AgentOptions.cs

- Mod: public static class AgentOptions
- Add: private static Configuration Config { get; set; } // Explicitly initialized before startup.
- Mod: public static void Initialize(ConfigSource source) // Load YAML only.
- Add: private static string ReadPolicyId(string key) // Reject empty IDs on access.
- Rem: public static int Version { get; } // Unused configuration key.
- Mod: public static string AgentStorage { get; }
- Mod: public static DirectoryInfo Workspace { get; } // Resolve the configured path and create the directory on access.
- Mod: public static IReadOnlyDictionary<string, PolicySettings> Policies { get; }
- Add: public static class Server { public static string Listen { get; } }
- Rem: public sealed class AgentServerOptions
- Rem: public Dictionary<string, object?> PolicyDefinitions { get; set; }
- Rem: public AgentRuntimeMessages Messages { get; set; } // Global defaults are not a complete effective section.
- Mod: public class AgentRuntimeMessages(Configuration config)
- Mod: public virtual string Continue { get; }
- Mod: public virtual string PolicyCorrection { get; }
- Mod: public virtual string CommandCorrection { get; }
- Mod: public virtual string CommandResults { get; }
- Mod: public virtual string ProtocolIntro { get; }
- Mod: public virtual string ShellContext { get; }
- Add: public virtual string Initial { get; }
- Add: public virtual string PolicyInstructions { get; }
- Add: public virtual string TruncationNotice { get; }
- Add: public virtual string CompletionGuidance { get; }

File: src/Mezhs.Agent.Api/Configuration/AgentConfigLoader.cs

- Rem: public static class AgentConfigLoader

File: src/Mezhs.Agent.Api/Configuration/YamlModelMapper.cs

- Rem: public static class YamlModelMapper

File: src/Mezhs.Agent.Api/Configuration/InstructionTextLoader.cs

- Rem: public static class InstructionTextLoader

File: src/Mezhs.Agent.Api/Configuration/InstructionsConfiguration.cs

- Add: public static class InstructionsConfiguration
- Add: public static void Initialize(ConfigSource agentSource) // Load optional sidecar; values are checked on access.
- Add: public static IReadOnlyDictionary<string,string> Texts { get; }
- Add: private static string SourcePath { get; set; } // Preserve instruction file context for access-time failures.
- Add: private static T ReadWithFileContext<T>(string path, Func<T> read) // Shared file-specific diagnostics for load and access.
- Move: existing instruction ID and value validation from InstructionTextLoader.

File: src/Mezhs.Agent.Api/Policy/PolicyModels.cs

- Rem: public sealed class PolicyDefinition
- Rem: public sealed class PolicyCommandsDefinition
- Rem: public sealed class PolicyEnvironmentDefinition
- Rem: public sealed class PolicyCompletionDefinition
- Rem: public sealed class PolicyLimitsDefinition
- Mod: public class PolicySettings(Configuration config, string id)
- Add: internal PolicySettings WithInstructions(string instructions)
- Mod: public virtual string Name { get; }
- Mod: public virtual string ConnectionId { get; }
- Mod: public virtual string? DefaultModel { get; }
- Mod: public virtual string Instructions { get; }
- Mod: public virtual PolicyCommandSettings Commands { get; }
- Mod: public virtual PolicyEnvironmentSettings Environment { get; }
- Mod: public virtual PolicyCompletionSettings Completion { get; }
- Mod: public virtual PolicyLimitsSettings Limits { get; }
- Mod: public virtual AgentRuntimeMessages Messages { get; }
- Mod: public class PolicyCommandSettings(Configuration config)
- Mod: public virtual IReadOnlyList<string> Allow { get; }
- Mod: public virtual IReadOnlyList<string> Deny { get; }
- Mod: public class PolicyEnvironmentSettings(Configuration config)
- Mod: public virtual IReadOnlyList<string> Allow { get; }
- Mod: public class PolicyCompletionSettings(Configuration config)
- Mod: public virtual bool RequireDone { get; }
- Mod: public virtual IReadOnlyList<string> RequiredSuccessfulCommands { get; }
- Mod: public class PolicyLimitsSettings(Configuration config)
- Mod: public virtual ushort CommandTimeoutSeconds { get; }
- Move: existing command and environment normalization helpers from PolicyDecoder. Share command normalization between Commands and Completion.

File: src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs

- Mod: public IReadOnlyDictionary<string, PolicyContext> DecodePolicies(IReadOnlyDictionary<string, PolicySettings> policies, IReadOnlyDictionary<string,string>? instructionTexts = null)
- Mod: private PolicyContext Compile(string id, PolicySettings settings, IReadOnlyDictionary<string,string>? instructionTexts)
- Rem: private static IReadOnlyList<string> NormalizeCommandNames(IEnumerable<string>? values, string path)
- Rem: private static IReadOnlyList<string> NormalizeEnvironmentNames(IEnumerable<string>? values, string path)
- Retain instruction expansion, effective snapshot serialization and enforcement compilation.

File: src/Mezhs.Agent.Api/Services/PolicyRegistry.cs

- Mod: public PolicyRegistry(IReadOnlyDictionary<string, PolicySettings> policies, IReadOnlyDictionary<string,string> instructionTexts)
- Add: private readonly IReadOnlyDictionary<string, PolicyContext> _policies
- Mod: public PolicyContext Get(string policyId)
- Mod: public IReadOnlyList<AgentPolicyView> GetViews()
- Retain GetView and Snapshot.

File: src/Mezhs.Api/Program.cs

- Mod: top-level startup // Initialize MezhsOptions before host creation.

File: src/Mezhs.Agent.Api/Program.cs

- Mod: top-level startup // Initialize Core, Agent and instruction roots. Compile and register PolicyRegistry before host creation. Register services with explicit required settings.

File: src/Mezhs.Api/MezhsApi.cs

- Mod: public static WebApplicationBuilder AddMezhsApi(this WebApplicationBuilder builder, string? listenerOverride = null) // Register services with captured configuration values.

File: src/Mezhs.Api/Services/ChatStore.cs

- Mod: public sealed class ChatStore(string storageRoot)

File: src/Mezhs.Api/Services/FileStore.cs

- Mod: public sealed class FileStore(string storageRoot)

File: src/Mezhs.Api/Services/IntegrationHost.cs

- Mod: public sealed class IntegrationHost(int browserIdleMinutes, string electronDirectory, ChatStore store) : IBrowserIntegrationHost

File: src/Mezhs.Api/Services/IntegrationRegistry.cs

- Mod: public IntegrationRegistry(IReadOnlyList<ConnectionOptions> connections, IIntegrationHost host)
- Mod: private static IntegrationBase Create(ConnectionOptions configured, IIntegrationHost host, IReadOnlyDictionary<string,Type> registrations) // Construct independent runtime IntegrationLimits.

File: src/Mezhs.Agent.Api/Persistence/AgentStore.cs

- Mod: public sealed class AgentStore(string databasePath)

File: src/Mezhs.Agent.Api/Commands/Shell.cs

- Mod: public sealed class Shell(ExecutorService executor, string workspace)

File: src/Mezhs.Agent.Api/Services/AgentAttachmentStaging.cs

- Mod: public sealed class AgentAttachmentStaging(AgentStore store, FileStore files, IntegrationRegistry integrations, string workspace)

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

ConfigPath -> YamlConfig -> Configuration(yaml content) -> static root initialization -> typed access and owning-boundary checks -> application composition.

Configuration stores an immutable parsed mapping. GetValue converts selected scalar values with Convert.ChangeType and uses YamlDotNet for structured values. GetSection, GetSections and GetMapping return views over immutable memory. No file read or YAML reparse occurs when creating a section. Merge, WithSection and WithValue return independent configurations and never change their inputs. Use nullable types for optional values. Missing and explicit null values use the same property default through ??. Invalid scalar conversions surface from Convert.ChangeType. Use GetMemberValue for matching property names; keep explicit paths and differently named keys. Remove unused version and transport.type keys from shipped YAML and fixtures. Unsigned idleMinutes rejects values outside 0 through 65535. Core may have no connections or duplicate display names. Agent passes Workspace.FullName to services. Agent API uses its configured listener directly; other exposure restrictions remain unchanged.

Static root initialization loads the candidate before publishing it. Core and Agent read typed values on access; initialization loads YAML only. Agent connection lookup remains at the consuming boundary. Initialization is sequential and must finish before consumers start; concurrent reinitialization is not supported. Failed YAML loading must not replace a previously loaded configuration. Semantic value failures occur on access, not during loading. Initialization is a startup operation, not a live reload feature. Existing services capture their required configuration values at composition time.

Ignore unused mapping keys. Do not maintain a second schema or implement reflection validation. Global messages are potentially incomplete defaults. Merge messages for each policy before validating required message values. Preserve instruction sidecar root tolerance and optional-file behavior.

Core connection normalization belongs to ConnectionOptions. Typed connection properties validate values on access. IntegrationRegistry owns connection registration and duplicate-ID failure. Construct independent IntegrationLimits at the integration boundary.

AgentOptions constructs typed policy instances over immutable effective mappings. PolicyDecoder expands instruction references through WithInstructions and compiles policy enforcement. Serialize existing effective policy fields and four new message fields only. Exclude container internals and configuration metadata. Existing compiled policies retain independent immutable settings when a root is initialized again. Restart recovery semantics remain unchanged.

Prompt composition uses nonrecursive substitution over the original template. The execution envelope is fixed runtime metadata. BuildInitial prepends it in code; messages.initial contains only configurable prompt text. Preserve bootstrap conditions, shell context, truncation limit, prompt origins and DONE guidance. Four message keys replace the previous five-key proposal. Reject missing errors on rejected completion. Preserve null and blank result normalization. PolicyDecoder and other AgentWorker prose remain outside scope.

## PlanReview clarifications

- Keep validation at the typed property or consuming boundary. Do not add generic root Validate passes. Compile cross-file instruction references and policy enforcement before host startup. Root initialization does not promise a transaction across separate configuration files.
- Preserve trimmed, case-insensitive policy IDs and duplicate detection. Keep instruction text IDs case-sensitive and validate scalar, nonempty values, duplicate IDs and file-specific diagnostics.
- Put defaults in virtual get-only instance properties and static root getters. Use nullable typed reads with ??. Explicit null overrides therefore use the same defaults as omitted values. Wrong scalar types fail through Convert.ChangeType. Returned collection values must not expose mutable backing YAML nodes. Test these boundaries without introducing another configuration abstraction.

## Owner decisions

The owner accepted the static-root and content-based configuration container direction. Ordinary connection and policy classes use composition. The owner approved immutable containers, startup initialization, explicit service dependencies, the revised structural inventory, the four message keys and removal of the missing-error fallback after independent PlanReview on 2026-12-04. Development is authorized.

## Verification and documentation

File: tests/policy-decoder.ps1

- Mod: generated C# probe // Use static root initialization and PolicyRegistry. Preserve policy assertions and add configuration, detached policy and prompt tests.

File: tests/mezhs.agent.test.yaml

- Add: four required message keys.

File: tests/agent-cancel-recovery.ps1, tests/agent-attachment-staging.ps1, tests/agent-store-migration.ps1, tests/Mezhs.ChatStore.TestApp/Program.cs

- Mod: existing configuration construction fixtures // Use direct service constructor arguments. No production test-only constructors.

File: tests/Mezhs.Diagnostics.RemoteIpTestHost/Program.cs, tests/browser-limits-config.ps1

- Mod: loader calls and configuration fixtures // Use explicit root initialization and preserve existing assertions.

File: tests/architecture.ps1, tests/agent-architecture.ps1

- Mod: configuration structure assertions // Verify shared immutable container, static roots, separation of Agent and Core, Agent API listener composition and removal of obsolete loaders and duplicate models.

File: .gotham/docs/architecture/core.md, .gotham/docs/architecture/agent.md, .gotham/docs/specifications/current/agent-runtime.md

- Mod: configuration and prompt contracts.

Run Release build, architecture probes, policy decoder, browser limits, store, attachment, recovery and Agent API tests. Verify standalone migration, base and override merge, required values and ignored unused keys, optional sidecar, memory-only access, independent policies and effective snapshots. Include incomplete global message defaults completed by policy overrides, invalid effective messages, mutation attempts against exposed collections, and snapshot field-set comparison. Verify invalid policies fail before host startup. Test repeated initialization, failures on access, and retention of existing service and policy settings. Verify prompt parity, raw task and JSON, literal placeholders and truncation boundary. Run isolated live Agent verification per project Testing override.

## Change summary

- Production files: 2 new, 4 removed, 19 modified.
- Remove four obsolete typed loaders and mappers, LoadedYaml, duplicate policy definition classes and redundant instance-only root sections.
- Add Configuration, InstructionsConfiguration and ConnectionLimitsOptions.
- Convert MezhsOptions and AgentOptions to static roots.
- Preserve independent typed connection and policy instances.
- Replace whole-configuration service dependencies with required constructor values.
- Add four prompt message properties and YAML keys.
- Verification files: 10 modified. Documentation files: 3 modified.
- No new package, inheritance hierarchy, live reload service or separate template engine.
- Independent PlanReview and owner approval required before Development.

## Owner-approved simplification correction (2026-12-05)

- Property getters derive matching YAML names from CallerMemberName. Keep explicit names for actual external contracts.
- Static roots store directly assigned configuration and source properties. Do not validate references or values in Initialize. PolicyRegistry compilation still consumes effective policy fields before host startup.
- Missing or null mapping sections use an empty mapping; optional policies and command collections may be empty. Required values fail on access.
- Preserve the existing signed int browser limits range using unsigned conversion and a checked cast. Use positive ushort command timeout (1–65535 seconds).
- Keep existing browser project, host interface and session lifetime. Remove only the independent IntegrationHost DI registration; construct the adapter where the registry needs it, with its required values. No new singleton or configuration project.
- Keep command registry and enums. Use registry lookup and distinct read-only command lists, with default denial and reserved environment checks intact.
