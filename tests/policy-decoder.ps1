$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('mezhs-policy-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null

try {
    $agentProject = Join-Path $root 'src\Mezhs.Agent.Api\Mezhs.Agent.Api.csproj'
    # Standalone publishing must carry all three samples: implicit startup copies
    # instructions.yaml before the Agent config loader can read any policies.
    $publishedAgent = Join-Path $temp 'standalone agent publish'
    dotnet publish $agentProject -c Release --no-restore --nologo -o $publishedAgent
    if ($LASTEXITCODE -ne 0) { throw "Agent publish probe failed." }
    foreach ($sample in @('agent.yaml', 'mezhs.yaml', 'instructions.yaml')) {
        if (-not (Test-Path -LiteralPath (Join-Path $publishedAgent $sample))) {
            throw "Standalone Agent publish is missing required sample $sample."
        }
    }

    $configPath = Join-Path $PSScriptRoot 'mezhs.agent.test.yaml'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$agentProject" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $temp 'Test.csproj') -Encoding UTF8

    @'
using Mezhs.Agent.Commands;
using Mezhs.Agent.Configuration;
using Mezhs.Configuration;
using Mezhs.Agent.Models;
using Mezhs.Agent.Persistence;
using Mezhs.Agent.Policy;
using Mezhs.Agent.Services;
using Mezhs.Api.Contracts;
using Mezhs.Console.Executor;
using Mezhs.Api.RichUi;
using Mezhs.Api.Contracts.RichUi;
using Microsoft.Data.Sqlite;

foreach (var type in new[] { typeof(ConnectionOptions), typeof(ConnectionLimitsOptions), typeof(PolicySettings),
    typeof(PolicyCommandSettings), typeof(PolicyEnvironmentSettings), typeof(PolicyCompletionSettings),
    typeof(PolicyLimitsSettings), typeof(AgentRuntimeMessages) })
{
    Assert(type.GetProperties().All(property => property.GetMethod is { IsVirtual: true, IsFinal: false } && property.SetMethod is null),
        $"Configuration type {type.Name} must expose only virtual get-only properties.");
}

IReadOnlyDictionary<string, PolicyContext> ReadAgent(ConfigSource source)
{
    AgentOptions.Initialize(source);
    InstructionsConfiguration.Initialize(source);
    var registry = new PolicyRegistry(AgentOptions.Policies, InstructionsConfiguration.Texts);
    return registry.GetViews().ToDictionary(view => view.Id, view => registry.Get(view.Id), StringComparer.OrdinalIgnoreCase);
}

MezhsOptions.Initialize(new ConfigSource(args[1]));
var options = ReadAgent(new ConfigSource(args[0]));
Assert(MezhsOptions.Connections.Single(connection => connection.Id == "test").DefaultModel == "mock-fast",
    "Core connection default model was not loaded from independent Core YAML.");
var minimal = new PolicySettings(new Configuration("connectionId: test"), "minimal");
Assert(minimal.Commands.Allow.Count == 0 && minimal.Commands.Deny.Count == 0 &&
       minimal.Environment.Allow.Count == 0 && minimal.Completion.RequireDone &&
       minimal.Completion.RequiredSuccessfulCommands.Count == 0 && minimal.Limits.CommandTimeoutSeconds == 60,
    "Absent sections must use property defaults.");
var invalidTimeout = new PolicyLimitsSettings(new Configuration("commandTimeoutSeconds: 0"));
try { _ = invalidTimeout.CommandTimeoutSeconds; throw new Exception("Zero timeout was accepted."); }
catch (InvalidOperationException ex) when (ex.Message.Contains("must be positive", StringComparison.Ordinal)) { }
foreach (var value in new[] { "-1", "65536" })
{
    var limits = new PolicyLimitsSettings(new Configuration($"commandTimeoutSeconds: {value}"));
    try { _ = limits.CommandTimeoutSeconds; throw new Exception("Out-of-range timeout was accepted."); }
    catch (OverflowException) { }
}
try { _ = minimal.Messages.Initial; throw new Exception("Missing required template was accepted."); }
catch (InvalidOperationException ex) when (ex.Message.Contains("messages.initial", StringComparison.Ordinal)) { }
var legacyConfig = Path.Combine(Path.GetTempPath(), $"mezhs-legacy-agent-{Guid.NewGuid():N}.yaml");
try
{
    File.WriteAllText(legacyConfig, File.ReadAllText(args[0]) + "\nconnections: []\n");
    var legacyOptions = ReadAgent(new ConfigSource(legacyConfig));
    Assert(legacyOptions.Keys.ToHashSet().SetEquals(options.Keys),
        "Unused Agent connection definitions must not change policy loading.");
}
finally { File.Delete(legacyConfig); }


var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(args[0])!)!.FullName;
var defaultAgentOptions = ReadAgent(new ConfigSource(Path.Combine(repositoryRoot, "agent.yaml")));
var os = OperatingSystem.IsWindows() ? "Windows" :
    OperatingSystem.IsLinux() ? "Linux" : OperatingSystem.IsMacOS() ? "macOS" : "Unknown OS";
Assert(defaultAgentOptions.Keys.ToHashSet().SetEquals(new[] { "generic", "gotham" }),
    "Production policy IDs must be generic and gotham.");
foreach (var name in new[] { "generic", "gotham" })
{
    var policy = defaultAgentOptions[name];
    Assert(policy.Settings.Instructions.Contains("You are a MEŽS agent operating", StringComparison.Ordinal),
        $"Default {name} policy did not expand its shared instructions.");
    Assert(!policy.ModelInstructions.Contains("{mezhs_default}", StringComparison.Ordinal),
        $"Default {name} policy retained an unresolved shared instruction reference.");
    Assert(policy.Snapshot.Contains("MEŽS runtime on {OS}", StringComparison.Ordinal),
        $"Default {name} snapshot did not retain compiled instructions before OS substitution.");
    Assert(policy.Settings.Commands.Allow.SequenceEqual(new[] { "SH", "ATTACH" }),
        $"Default {name} command permissions changed.");
    // Policy instructions are not Agent replies, so their illustrative command
    // tags never pass through the Agent Interpreter or Executor.
    Assert(policy.ModelInstructions.Contains("<SH>shell text</SH>", StringComparison.Ordinal),
        $"Default {name} instructions lost inline matched shell syntax.");
    Assert(!policy.ModelInstructions.Contains("escape", StringComparison.OrdinalIgnoreCase),
        $"Default {name} instructions contain unnecessary escape-specific guidance.");
}
var exampleExecution = new ExecutionRecord
{
    ExecutionId = "exec-config-probe", CorrelationId = "exec-config-probe",
    Kind = AgentExecutionKind.Agent, PolicyId = "generic", ConnectionId = "chatgpt-sub",
    Source = "manual", Status = AgentExecutionStatus.Running, Request = "Test instructions",
    PolicySnapshot = defaultAgentOptions["generic"].Snapshot
};
var initialPrompt = new AgentPromptBuilder()
    .BuildInitial(exampleExecution, defaultAgentOptions["generic"], true).Content;
Assert(initialPrompt.Contains($"MEŽS runtime on {os}", StringComparison.Ordinal),
    "Runtime startup did not resolve the host OS in shared instructions.");
Assert(!initialPrompt.Contains("{OS}", StringComparison.Ordinal),
    "Runtime startup left an OS placeholder unresolved.");
Assert(initialPrompt.Replace("\r\n", "\n", StringComparison.Ordinal)
       .Contains("Task:\nTest instructions", StringComparison.Ordinal),
    "Runtime startup lost the task content.");
Assert(initialPrompt.Contains("Host shell:", StringComparison.Ordinal),
    "Runtime startup omitted the configured shell context.");
Assert(initialPrompt.Contains("Receiving these instructions is evidence", StringComparison.Ordinal),
    "Default instructions lost runtime availability guidance.");
var genericPolicy = defaultAgentOptions["generic"];
var gothamPolicy = defaultAgentOptions["gotham"];
Assert(genericPolicy.Name == "ChatGPT Generic" && gothamPolicy.Name == "Gotham" &&
       genericPolicy.DefaultModel == "gpt-6-2-thinking::thinking-effort=extended" &&
       gothamPolicy.DefaultModel == genericPolicy.DefaultModel &&
       !genericPolicy.Settings.Completion.RequireDone && !gothamPolicy.Settings.Completion.RequireDone &&
       genericPolicy.Settings.Limits.CommandTimeoutSeconds == 120 && gothamPolicy.Settings.Limits.CommandTimeoutSeconds == 120,
    "Production policy names, model, timeout or completion rules are incorrect.");
Assert(gothamPolicy.Settings.Instructions.Contains("Your primary task is to communicate with the Gotham console", StringComparison.Ordinal) &&
       !gothamPolicy.Settings.Instructions.Contains("{mezhs_gotham}", StringComparison.Ordinal),
    "Gotham policy did not expand instruction references.");
var productionPrompts = new AgentPromptBuilder();
Assert(productionPrompts.BuildContinue(gothamPolicy).Content == "Continue interacting with the Gotham console." &&
       !productionPrompts.BuildContinue(genericPolicy).Content.Contains("Gotham console", StringComparison.Ordinal),
    "Gotham continuation override leaked or was not applied.");
Assert(productionPrompts.BuildCommandResults([new Result("SH", "1", true, 0, "literal {continue}", null)], gothamPolicy).Content.Contains("literal {continue}", StringComparison.Ordinal) &&
       productionPrompts.BuildCommandResults([], gothamPolicy).Content.Contains("Continue interacting with the Gotham console.", StringComparison.Ordinal),
    "Result continuation or opaque result data was not preserved.");
Assert(gothamPolicy.Snapshot.Contains("Continue interacting with the Gotham console.", StringComparison.Ordinal),
    "Gotham messages were not persisted in the policy snapshot.");

string NormalizeNewlines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
var expectedPrefix = $"[MEŽS AGENT EXECUTION {exampleExecution.ExecutionId}]\n\n";
var expectedTask = $"Task:\n{exampleExecution.Request}";
var expectedBootstrap = "Policy instructions:\n" + genericPolicy.ModelInstructions.Replace("{OS}", os, StringComparison.Ordinal) + "\n\n" +
    genericPolicy.Settings.Messages.ShellContext.Replace("{shell}", OperatingSystem.IsWindows() ? "cmd.exe on Windows" : "/bin/sh on Unix-like systems").Replace("{timeout}", genericPolicy.Settings.Limits.CommandTimeoutSeconds.ToString()) + "\n\n" +
    genericPolicy.Settings.Messages.ProtocolIntro + "\n";
Assert(NormalizeNewlines(initialPrompt) == NormalizeNewlines(expectedPrefix + expectedBootstrap + expectedTask), "Initial prompt differs from original composition.");
Assert(NormalizeNewlines(productionPrompts.BuildInitial(exampleExecution, genericPolicy, false).Content) == expectedPrefix + expectedTask,
    "Initial prompt without bootstrap differs from original composition.");
var resultText = productionPrompts.BuildCommandResults([new Result("SH", "1", true, 0, new string('x', 16001), null)], genericPolicy).Content;
Assert(resultText.Contains(new string('x', 16000) + "\\n[command result truncated in prompt; full result remains in execution history]") && !resultText.Contains(new string('x', 16001)), "Command output truncation changed.");
var snapshot = new Mezhs.Configuration.Configuration(genericPolicy.Snapshot);
var snapshotKeys = new[] { "name", "connectionId", "defaultModel", "instructions", "commands", "environment", "completion", "limits", "messages" };
Assert(snapshot.GetValue<Dictionary<string, object?>>()!.Keys.ToHashSet().SetEquals(snapshotKeys),
    "Effective policy snapshot field set changed.");
var messageKeys = new[] { "continue", "policyCorrection", "commandCorrection", "commandResults", "protocolIntro", "shellContext", "initial", "policyInstructions", "truncationNotice", "completionGuidance" };
Assert(snapshot.GetValue<Dictionary<string, object?>>("messages")!.Keys.ToHashSet().SetEquals(messageKeys),
    "Effective snapshot message field set changed.");

var configScratch = Path.Combine(Path.GetTempPath(), $"mezhs config overrides {Guid.NewGuid():N}");
Directory.CreateDirectory(configScratch);
var savedDirectory = Environment.CurrentDirectory;
try
{
    var defaultCore = Path.Combine(configScratch, "mezhs.yaml");
    var localCore = Path.Combine(configScratch, "mezhs.local.yaml");
    var overrideCore = Path.Combine(configScratch, "mezhs.override.yaml");
    var defaultAgent = Path.Combine(configScratch, "agent.yaml");
    var localAgent = Path.Combine(configScratch, "agent.local.yaml");
    var overrideAgent = Path.Combine(configScratch, "agent.override.yaml");
    var defaultTexts = Path.Combine(configScratch, "instructions.yaml");
    var localTexts = Path.Combine(configScratch, "instructions.local.yaml");
    var overrideTexts = Path.Combine(configScratch, "instructions.override.yaml");
    File.WriteAllText(defaultCore, File.ReadAllText(Path.Combine(repositoryRoot, "mezhs.yaml")));
    File.WriteAllText(defaultAgent, File.ReadAllText(args[0]));
    File.WriteAllText(defaultTexts, "texts:\n  mezhs_default: Default text\n");
    File.WriteAllText(localCore, "legacy Core copy");
    File.WriteAllText(localAgent, "legacy Agent copy");
    File.WriteAllText(localTexts, "legacy instruction copy");

    Environment.CurrentDirectory = configScratch;
    var coreSource = ConfigPath.FindWithOverride([], "mezhs.yaml");
    var agentSource = ConfigPath.FindWithOverride([], "agent.yaml");
    Assert(coreSource == new ConfigSource(defaultCore, Overridable: true) &&
           !File.Exists(overrideCore) && File.Exists(localCore),
        "Config path selection unexpectedly managed personal files.");
    Assert(agentSource == new ConfigSource(defaultAgent, Overridable: true),
        "Default Agent config was not marked overridable.");

    MezhsOptions.Initialize(coreSource);
    Assert(MezhsOptions.Connections.Count > 0 && !File.Exists(localCore) &&
           File.ReadAllText(overrideCore).TrimStart().StartsWith('#'),
        "Core YAML loading did not remove its legacy copy and create a comment-only override.");
    var initialAgent = ReadAgent(agentSource);
    Assert(initialAgent.Count > 0 && !File.Exists(localAgent) && !File.Exists(localTexts) &&
           File.ReadAllText(overrideAgent).TrimStart().StartsWith('#') &&
           File.ReadAllText(overrideTexts).TrimStart().StartsWith('#'),
        "Agent YAML loading did not remove legacy copies and create comment-only overrides.");
    File.WriteAllText(overrideCore, """
        connections:
          - id: chatgpt-sub
            name: ChatGPT Account ONE
            limits:
              maxParallel: 3
              minInterval: 15000
          - id: chatgpt-sub2
            name: ChatGPT Account TWO
            integration: chatgpt-web-account
            workspace: Mezhs
            defaultModel: gpt-5-6-thinking::thinking-effort=extended
            limits:
              maxParallel: 2
              minInterval: 5000
        """);
    MezhsOptions.Initialize(coreSource);
    var existingConnection = MezhsOptions.Connections.Single(item => item.Id == "chatgpt-sub");
    var addedConnection = MezhsOptions.Connections.Single(item => item.Id == "chatgpt-sub2");
    Assert(existingConnection.Name == "ChatGPT Account ONE" &&
           existingConnection.Integration == "chatgpt-web-account" &&
           existingConnection.Limits.MaxParallel == 3 &&
           existingConnection.Limits.MinInterval == 15000,
        "Core override did not recursively merge an existing connection by ID.");
    Assert(addedConnection.Name == "ChatGPT Account TWO" &&
           addedConnection.Workspace == "Mezhs" &&
           addedConnection.Limits.MaxParallel == 2,
        "Core override did not append a new connection.");

    File.WriteAllText(overrideAgent, "policies:\n  low:\n    name: Overridden policy\n");
    File.WriteAllText(overrideTexts, "texts:\n  mezhs_default: |\n    Personal instructions on {OS}.\n    Use <SH>code</SH>.\n    Use <ATTACH>file</ATTACH>.\n");
    var referencedAgent = File.ReadAllText(defaultAgent).Replace(
        "instructions: Complete the assigned deterministic test task.",
        "instructions: \"{mezhs_default}\"", StringComparison.Ordinal);
    File.WriteAllText(defaultAgent, referencedAgent);
    var mergedAgent = ReadAgent(agentSource);
    Assert(mergedAgent["low"].Name == "Overridden policy" &&
           mergedAgent["low"].Settings.Instructions.Contains("Personal instructions", StringComparison.Ordinal),
        "Agent and instruction overrides did not use the shared recursive merge.");

    // All message types use the same merge and prompt path, with isolated defaults.
    File.WriteAllText(overrideAgent, """
        messages:
          continue: Global continuation
        policies:
          low:
            messages:
              continue: Local continuation
              policyCorrection: "Local policy {error}"
              commandCorrection: "Local command {error}"
              commandResults: "Local results {json}"
              protocolIntro: Local protocol
              shellContext: "Local shell {shell} timeout {timeout}"
              initial: "Local initial {task}"
              policyInstructions: "Local instructions {instructions}"
              truncationNotice: Local truncation
              completionGuidance: "Local completion {done}"
        """);
    var messageOptions = ReadAgent(agentSource);
    var localPolicy = messageOptions["low"];
    var fallbackPolicy = messageOptions["mid"];
    var localPrompts = new AgentPromptBuilder();
    Assert(localPrompts.BuildContinue(localPolicy).Content == "Local continuation" &&
           localPrompts.BuildContinue(fallbackPolicy).Content == "Global continuation" &&
           localPrompts.BuildPolicyCorrection("evidence", localPolicy).Content == "Local policy evidence" &&
           localPrompts.BuildCommandCorrection("error", localPolicy).Content == "Local command error" &&
           localPrompts.BuildCommandResults([], localPolicy).Content == "Local results []" &&
           localPrompts.BuildInitial(exampleExecution, localPolicy, true).Content == expectedPrefix + "Local initial Test instructions" &&
           localPolicy.Settings.Messages.PolicyInstructions == "Local instructions {instructions}" &&
           localPolicy.Settings.Messages.TruncationNotice == "Local truncation" &&
           localPolicy.Settings.Messages.CompletionGuidance == "Local completion {done}" &&
           fallbackPolicy.Settings.Messages.PolicyCorrection == options["low"].Settings.Messages.PolicyCorrection,
        "Message overrides were not resolved consistently or leaked into another policy.");
    Assert(localPolicy.Snapshot.Contains("Local protocol", StringComparison.Ordinal),
        "Policy snapshot did not retain effective message overrides.");
    File.WriteAllText(overrideAgent, "policies:\n  low:\n    name: Overridden policy\n");

    foreach (var invalid in new[] { "messages: {initial: null}", "messages: {initial: '   '}" })
    {
        File.WriteAllText(overrideAgent, invalid);
        var rejected = false;
        AgentOptions.Initialize(agentSource);
        try { _ = AgentOptions.Policies["low"].Messages.Initial; }
        catch (InvalidOperationException) { rejected = true; }
        Assert(rejected && localPolicy.Settings.Messages.Initial == "Local initial {task}",
            "Invalid template was accepted on access or changed detached policy settings: " + invalid);
    }
    File.WriteAllText(overrideAgent, "messages: {unknownTemplate: text}\nunknownRoot: ignored");
    var ignoredOptions = ReadAgent(agentSource);
    Assert(ignoredOptions["low"].Settings.Messages.Initial == options["low"].Settings.Messages.Initial &&
           !ignoredOptions["low"].Snapshot.Contains("unknownTemplate", StringComparison.Ordinal),
        "Unused keys must not change effective messages or snapshots.");
    File.WriteAllText(overrideAgent, """
        server: {listen: null}
        agentStorage: null
        workspace: null
        policies:
          low:
            completion: {requireDone: null}
            limits: {commandTimeoutSeconds: null}
        """);
    var nullableDefaults = ReadAgent(agentSource);
    Assert(AgentOptions.Server.Listen == "http://127.0.0.1:5060" &&
           AgentOptions.AgentStorage == YamlConfig.ResolvePath(agentSource, "data/agent.sqlite") &&
           AgentOptions.Workspace.FullName == YamlConfig.ResolvePath(agentSource, ".") &&
           nullableDefaults["low"].Settings.Completion.RequireDone &&
           nullableDefaults["low"].Settings.Limits.CommandTimeoutSeconds == 60,
        "Explicit null Agent and policy overrides did not use property defaults.");

    File.WriteAllText(overrideAgent, "workspace: created-workspace");
    AgentOptions.Initialize(agentSource);
    var createdWorkspace = AgentOptions.Workspace;
    Assert(createdWorkspace.Exists && createdWorkspace.FullName == YamlConfig.ResolvePath(agentSource, "created-workspace"),
        "Agent workspace was not created at its resolved path.");

    File.WriteAllText(overrideAgent, "policies: {low: {name: Overridden policy}}");
    Assert(localPrompts.BuildPolicyCorrection("literal {error}", localPolicy).Content == "Local policy literal {error}",
        "Prompt substitution recursively interpreted inserted text.");

    var savedOverride = File.ReadAllText(overrideCore);
    File.WriteAllText(overrideCore, """
        connections:
          - id: chatgpt-sub
            limits:
              maxParallel: null
              minInterval: null
        """);
    MezhsOptions.Initialize(coreSource);
    var nullableCoreLimits = MezhsOptions.Connections.Single(item => item.Id == "chatgpt-sub").Limits;
    Assert(nullableCoreLimits.MaxParallel == 1 && nullableCoreLimits.MinInterval == 0,
        "Explicit null Core override limits did not use property defaults.");
    File.WriteAllText(overrideCore, savedOverride);
    MezhsOptions.Initialize(coreSource);
    Assert(File.ReadAllText(overrideCore) == savedOverride,
        "Subsequent load overwrote personal overrides.");
    var explicitPath = Path.Combine(configScratch, "custom config.yaml");
    File.WriteAllText(explicitPath, "custom");
    Assert(ConfigPath.FindWithOverride(["--config", explicitPath], "agent.yaml") == new ConfigSource(explicitPath) &&
           ConfigPath.FindWithOverride(["--mezhs-config", explicitPath], "mezhs.yaml", "--mezhs-config") == new ConfigSource(explicitPath),
        "Explicit configuration paths unexpectedly gained an override.");

    var customDirectory = Path.Combine(configScratch, "separate config");
    Directory.CreateDirectory(customDirectory);
    var explicitAgent = Path.Combine(customDirectory, "agent.custom.yaml");
    var explicitInstructions = Path.Combine(customDirectory, "instructions.yaml");
    File.WriteAllText(explicitAgent, File.ReadAllText(args[0]));
    Assert(ConfigPath.FindWithOverride(["--config", explicitAgent], "agent.yaml") == new ConfigSource(explicitAgent) &&
           !File.Exists(explicitInstructions),
        "Explicit Agent config incorrectly created an instructions sidecar.");
    var completeYaml = File.ReadAllText(args[0]);
    var policyStart = completeYaml.IndexOf("policies:", StringComparison.Ordinal);
    var incompleteDefaults = System.Text.RegularExpressions.Regex.Replace(completeYaml[..policyStart], @"(?ms)^  initial:.*?(?=^  [A-Za-z]+:|\z)", string.Empty);
    var completedPolicies = System.Text.RegularExpressions.Regex.Replace(completeYaml[policyStart..], @"(?m)^  [\w-]+:\r?$", match => match.Value.TrimEnd() + "\n    messages: {initial: Custom template}");
    File.WriteAllText(explicitAgent, incompleteDefaults + completedPolicies);
    var completed = ReadAgent(new ConfigSource(explicitAgent));
    Assert(completed.Values.All(policy => policy.Settings.Messages.Initial == "Custom template"), "Incomplete global defaults were not completed by policy overrides.");
    var mutationRejected = false;
    try { ((IList<string>)completed["low"].Settings.Commands.Allow).Add("ATTACH"); }
    catch (NotSupportedException) { mutationRejected = true; }
    Assert(mutationRejected && completed["low"].Settings.Commands.Allow.SequenceEqual(new[] { "SH" }), "Effective command permissions were mutable.");
    File.WriteAllText(explicitAgent, completeYaml);
    var noSidecar = ReadAgent(new ConfigSource(explicitAgent));
    Assert(noSidecar["low"].Settings.Instructions == "Complete the assigned deterministic test task.",
        "Explicit legacy policy should load without an instructions sidecar.");

    File.WriteAllText(explicitInstructions, "texts:\n  mezhs_default: Custom sidecar text\n");
    var referencedExternalAgent = File.ReadAllText(args[0]).Replace(
        "instructions: Complete the assigned deterministic test task.",
        "instructions: \"{mezhs_default}\"", StringComparison.Ordinal);
    File.WriteAllText(explicitAgent, referencedExternalAgent);
    var explicitWithSidecar = ReadAgent(new ConfigSource(explicitAgent));
    Assert(explicitWithSidecar["low"].Settings.Instructions == "Custom sidecar text",
        "Explicit Agent config failed to use its manually supplied instructions sidecar.");

    File.WriteAllText(explicitAgent, File.ReadAllText(args[0]).Replace(
        "instructions: Complete the assigned deterministic test task.",
        "instructions: \"Print {shell} literally.\"", StringComparison.Ordinal));
    var literalPolicy = ReadAgent(new ConfigSource(explicitAgent));
    Assert(literalPolicy["low"].Settings.Instructions == "Print {shell} literally.",
        "Literal braces in a non-reference policy instruction were incorrectly expanded.");

    var plainPolicies = ReadAgent(new ConfigSource(defaultAgent));
    Assert(mergedAgent["low"].Settings.Instructions.Contains("Personal instructions", StringComparison.Ordinal) &&
           plainPolicies["low"].Settings.Instructions == "Default text",
        "Override and base instruction files were not selected independently.");

    // Preserve contradictory personalized text on disk while appending the
    // authoritative runtime protocol in the assembled model instructions.
    var legacyText = "texts:\n  mezhs_default: |\n    Older personalized text.\n    Escape examples never execute.\n    Example: " +
        string.Concat((char)60, "SH", (char)62, "echo EXAMPLE", (char)60, "/SH", (char)62) + "\n";
    File.WriteAllText(overrideTexts, legacyText);
    var upgraded = ReadAgent(agentSource);
    var upgradedInstructions = upgraded["low"].ModelInstructions;
    Assert(upgradedInstructions.Contains("Older personalized text", StringComparison.Ordinal) &&
           upgradedInstructions.Contains("Authoritative runtime protocol", StringComparison.Ordinal) &&
           upgradedInstructions.Contains("to execute shell text, write <SH>shell text</SH> anywhere in the reply", StringComparison.Ordinal) &&
           upgradedInstructions.IndexOf("Authoritative runtime protocol", StringComparison.Ordinal) >
           upgradedInstructions.IndexOf("never execute", StringComparison.OrdinalIgnoreCase),
        "Older local instruction examples suppressed or overrode upgraded command semantics.");
    Assert(File.ReadAllText(overrideTexts) == legacyText,
        "Loading rewrote personalized instruction overrides.");

    File.WriteAllText(overrideTexts, "texts:\n  some_other_id: Unrelated\n");
    var preservedBaseText = ReadAgent(agentSource);
    Assert(preservedBaseText["low"].Settings.Instructions == "Default text",
        "Unrelated instruction override removed the base text.");

    File.WriteAllText(overrideTexts, "texts:\n  mezhs_default: \"{nested}\" \n");
    try
    {
        ReadAgent(agentSource);
        throw new Exception("Nested instruction reference was accepted.");
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("another reference", StringComparison.Ordinal)) { }

    foreach (var invalidText in new[] { "texts: {bad: null}", "texts: {bad: [one, two]}" })
    {
        File.WriteAllText(overrideTexts, invalidText);
        InstructionsConfiguration.Initialize(agentSource);
        var rejected = false;
        try { _ = InstructionsConfiguration.Texts; }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Invalid instructions file", StringComparison.Ordinal) && ex.Message.Contains(defaultTexts, StringComparison.Ordinal)) { rejected = true; }
        Assert(rejected, "Invalid instruction values must fail on access with the file context.");
    }
    File.WriteAllText(overrideTexts, "texts:\n  mezhs_default: one\n  mezhs_default: two\n");
    try
    {
        ReadAgent(agentSource);
        throw new Exception("Duplicate instruction ID was accepted.");
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("Invalid instructions file", StringComparison.Ordinal)) { }
}
finally
{
    Environment.CurrentDirectory = savedDirectory;
    Directory.Delete(configScratch, recursive: true);
}

MezhsOptions.Initialize(new ConfigSource(args[1]));
AgentOptions.Initialize(new ConfigSource(args[0]));
var normal = options["test"];
var done = options["test-done"];
var evidencePolicy = options["test-evidence"];
var timeoutPolicy = options["test-timeout"];

Assert(AgentOptions.Workspace.Exists, "Configured Agent workspace was not resolved to an existing directory.");
Assert(options["low"].Name == "Test Instant" &&
       options["low"].ConnectionId == "test" &&
       options["low"].DefaultModel == "mock-fast" &&
       options["mid"].Name == "Test Mid" &&
       options["mid"].ConnectionId == "test" &&
       options["mid"].DefaultModel == "mock-deep" &&
       options["high"].Name == "Test High" &&
       options["high"].ConnectionId == "test-alt" &&
       options["high"].DefaultModel == "mock-deep",
    "Low/mid/high Agent policy names and connection/model defaults were not loaded and normalized.");
Assert(normal.Settings.Commands.Allow.SequenceEqual(new[] { "SH" }), "Command allow-list was not compiled.");
Assert(normal.Settings.Environment.Allow.SequenceEqual(new[] { "TEST_AGENT_VALUE" }), "Environment allow-list was not compiled.");
Assert(!normal.Settings.Completion.RequireDone, "requireDone=false was not compiled.");
Assert(evidencePolicy.Settings.Completion.RequiredSuccessfulCommands.SequenceEqual(new[] { "SH" }),
    "Required successful command evidence was not compiled.");
Assert(evidencePolicy.ModelInstructions.Contains("successful execution evidence", StringComparison.OrdinalIgnoreCase),
    "Evidence requirement was not exposed to the model instructions.");
Assert(done.ModelInstructions.Contains("<DONE>", StringComparison.Ordinal), "DONE requirement was not exposed to model instructions.");
Assert(normal.Snapshot.Contains("TEST_AGENT_VALUE", StringComparison.Ordinal), "Policy snapshot lost environment rules.");

var now = DateTimeOffset.UtcNow;
var rootEvidence = new ExecutionEvidence(
    "root", null, "root", AgentExecutionKind.Agent, null, AgentExecutionStatus.Running,
    "task", null, null, null, now, now, null);
var successfulShell = new ExecutionEvidence(
    "shell-ok", "root", "root", AgentExecutionKind.Shell, "SH", AgentExecutionStatus.Completed,
    "echo ok", "stdout: ok", null, 0, now, now, now);
var failedShell = successfulShell with
{
    ExecutionId = "shell-failed",
    Status = AgentExecutionStatus.Failed,
    Result = null,
    Error = "failed",
    ExitCode = 1
};

var incomplete = done.EvaluateCompletion(new PolicyCompletionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence }), false));
Assert(incomplete.State == PolicyCompletionState.Incomplete, "Missing DONE was not treated as incomplete.");
var doneAccepted = done.EvaluateCompletion(new PolicyCompletionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence }), true));
Assert(doneAccepted.State == PolicyCompletionState.Accepted, "Valid DONE claim was rejected without evidence requirements.");
var evidenceMissing = evidencePolicy.EvaluateCompletion(new PolicyCompletionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence }), true));
Assert(evidenceMissing.State == PolicyCompletionState.Rejected && evidenceMissing.Error?.Contains("<SH>", StringComparison.Ordinal) == true,
    "DONE without required shell evidence was not rejected.");
var evidenceFailed = evidencePolicy.EvaluateCompletion(new PolicyCompletionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence, failedShell }), true));
Assert(evidenceFailed.State == PolicyCompletionState.Rejected, "Failed shell evidence incorrectly satisfied completion.");
var evidenceAccepted = evidencePolicy.EvaluateCompletion(new PolicyCompletionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence, successfulShell }), true));
Assert(evidenceAccepted.State == PolicyCompletionState.Accepted, "Successful shell evidence did not satisfy completion.");

var shellDefinition = Registry.Get(CommandBehavior.Shell);
var allowedAction = normal.ValidateAction(new PolicyActionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence }),
    new PolicyAction(shellDefinition, "echo hello")));
Assert(allowedAction.Allowed, "Structured SH action was rejected by an allowing policy.");
var deniedAction = done.ValidateAction(new PolicyActionContext(
    new PolicyEvaluationContext(rootEvidence, new[] { rootEvidence }),
    new PolicyAction(shellDefinition, "echo hello")));
Assert(!deniedAction.Allowed, "Unconfigured SH action was not denied by default.");

var parser = new CommandBatchAdapter();
// Instructions are not Agent replies. Their inline syntax examples are never
// dispatched as host actions, even if they are recognizable in isolation.
Assert(normal.ModelInstructions.Contains("shell text", StringComparison.Ordinal),
    "Compiled instructions must teach inline tag matching.");
var inlineReply = parser.Parse("before <SH>echo INLINE</SH> after");
Assert(inlineReply.Commands.SequenceEqual([new Command("SH", "echo INLINE")]) &&
       inlineReply.VisibleContent == "before  after",
    "Inline SH syntax or exact display subtraction failed.");
// DONE sequencing belongs to Agent, not the canonical display syntax.
string AgentTag(string name, bool closing = false) =>
    $"{(char)60}{(closing ? "/" : "")}{name}{(char)62}";
var agentShell = AgentTag("SH") + "echo CHECK" + AgentTag("SH", true);
var agentDone = AgentTag("DONE");
foreach (var invalidSequence in new[]
{
    agentDone + agentShell,
    agentDone + agentDone,
    agentShell + agentDone + agentShell,
})
{
    var rejected = false;
    try { _ = parser.Parse(invalidSequence); }
    catch (CommandParseException) { rejected = true; }
    Assert(rejected, "Agent adapter accepted a duplicate or non-final DONE marker.");
}
var validSequence = parser.Parse("prefix " + agentShell + agentDone + " suffix");
Assert(validSequence.Commands.Count == 2 &&
       validSequence.Commands[0] == new Command("SH", "echo CHECK") &&
       validSequence.Commands[1] == new Command("DONE", null) &&
       validSequence.VisibleContent == "prefix  suffix",
    "Agent adapter reordered commands or lost surrounding prose.");

const string standaloneSource = "before\n<SH>\necho one\necho two\n</SH>\n<DONE>\nafter";
var standaloneDocument = new RichDocumentParser().Parse(standaloneSource);
Assert(standaloneDocument.Document.Valid,
    "Standalone SH/DONE fixture failed canonical parsing: " +
    string.Join("; ", standaloneDocument.Document.Diagnostics.Select(diagnostic => diagnostic.Code)));
var parsed = parser.Parse(standaloneSource);
Assert(parsed.Commands.Count == 2, "Parser did not retain SH and DONE commands.");
Assert(parsed.Commands[0].Name == "SH" && parsed.Commands[0].Body == "\necho one\necho two\n",
    "Shell body was rewritten while parsing.");
Assert(parsed.Commands[1].Name == "DONE" && parsed.Commands[1].Body is null,
    "DONE marker was not parsed as a marker command.");
Assert(parsed.VisibleContent == "before\n\n\nafter",
    $"Protocol parser did not remove executable protocol from display content: '{parsed.VisibleContent}'.");

const string mappedSource = "visible before\n<SH timeout=\"15\" limit=\"2\" limitStart=\"1\" limitEnd=\"1\" regex=\"\">\necho mapped\n</SH>\n<DONE>\nvisible after";
var mappedDocument = new RichDocumentParser().Parse(mappedSource);
Assert(mappedDocument.Document.Valid,
    "Mapped SH/DONE fixture failed canonical parsing: " +
    string.Join("; ", mappedDocument.Document.Diagnostics.Select(diagnostic => diagnostic.Code)));
var mappedMessage = AgentApiMapper.ToView(
    new ApiChatHistoryMessage(
        "msg-view", "chat-view", normal.ConnectionId, "assistant", "agent",
        mappedSource,
        [], null, null, null, MessageStatus.Completed, null, now, now, now),
    parser);
Assert(mappedMessage.DisplayContent == "visible before\n\n\nvisible after",
    "Agent API did not own protocol stripping for Web display.");
Assert(mappedMessage.Commands.Count == 1 &&
       mappedMessage.Commands[0].Name == "SH" &&
       mappedMessage.Commands[0].Body == "\necho mapped\n" &&
       mappedMessage.Commands[0].CommandIndex == 0 &&
       mappedMessage.Commands[0].Parameters is { Count: 5 } parameters &&
       parameters["timeout"] == "15" && parameters["limit"] == "2" &&
       parameters["limitStart"] == "1" && parameters["limitEnd"] == "1" &&
       parameters["regex"] == "" && mappedMessage.CompletionClaimed,
    "Agent API protocol view lost SH attributes, body/index or DONE claim.");

var promptBuilder = new AgentPromptBuilder();
Assert(normal.Settings.Messages.ProtocolIntro!.Contains("Separate observed facts from hypotheses", StringComparison.Ordinal),
    "Initial Agent protocol lost evidence-calibration guidance.");
var commandResultPrompt = promptBuilder.BuildCommandResults(
    new[] { new Result("SH", "1", true, 0, "stdout: changed", null) },
    normal).Content;
Assert(commandResultPrompt.Contains("does not by itself prove the original cause", StringComparison.Ordinal),
    "Command-result prompt lost causality-calibration guidance.");
Assert(!promptBuilder.BuildContinue(normal).Content.Contains("<DONE>", StringComparison.Ordinal),
    "requireDone=false continuation still instructs DONE.");
Assert(promptBuilder.BuildContinue(done).Content.Contains("<DONE>", StringComparison.Ordinal),
    "requireDone=true continuation lost DONE guidance.");

var agentPath = Path.Combine(Path.GetTempPath(), $"mezhs-agent-policy-{Guid.NewGuid():N}.sqlite");
var executorPath = Path.Combine(Path.GetTempPath(), $"mezhs-executor-policy-{Guid.NewGuid():N}.sqlite");

try
{
    var store = new AgentStore(agentPath);
    store.Initialize();
    var executor = new ExecutorService(executorPath);
    var evaluations = new PolicyEvaluationService(store, executor);
    // This test exercises SH only; no ATTACH operation is dispatched.
    var interpreter = new Interpreter(parser, evaluations, new Shell(executor, AgentOptions.Workspace.FullName), null!);
    var emptyEnvironment = new Dictionary<string, string>();

    var serialA1 = store.TryCreateRootExecution(
        normal.Id, normal.ConnectionId, "chat_serial_a", "manual", null,
        "serial a1", emptyEnvironment, normal.Snapshot)
        ?? throw new InvalidOperationException("Could not admit serial execution A1.");
    Thread.Sleep(5);
    var serialA2 = store.TryCreateRootExecution(
        normal.Id, normal.ConnectionId, "chat_serial_a", "manual", null,
        "serial a2", emptyEnvironment, normal.Snapshot)
        ?? throw new InvalidOperationException("Could not admit serial execution A2.");
    Thread.Sleep(5);
    var parallelB = store.TryCreateRootExecution(
        normal.Id, normal.ConnectionId, "chat_parallel_b", "manual", null,
        "parallel b", emptyEnvironment, normal.Snapshot)
        ?? throw new InvalidOperationException("Could not admit parallel execution B.");

    var firstClaim = store.TryClaimNextQueuedExecution();
    Assert(firstClaim?.ExecutionId == serialA1.ExecutionId,
        "Durable queue did not claim the oldest eligible execution first.");
    var secondClaim = store.TryClaimNextQueuedExecution();
    Assert(secondClaim?.ExecutionId == parallelB.ExecutionId,
        "Same-chat work became Running instead of leaving capacity for another chat.");
    Assert(store.GetExecution(serialA2.ExecutionId)?.Status == AgentExecutionStatus.Queued,
        "Second execution for one chat did not remain durably queued while the first was active.");
    Assert(store.Complete(firstClaim!.ExecutionId, "done") && store.Complete(secondClaim!.ExecutionId, "done"),
        "Claimed queue test executions did not complete.");
    var thirdClaim = store.TryClaimNextQueuedExecution();
    Assert(thirdClaim?.ExecutionId == serialA2.ExecutionId,
        "Queued same-chat work was not claimable after its predecessor completed.");
    Assert(store.Complete(thirdClaim!.ExecutionId, "done"), "Final queue test execution did not complete.");

    var root = store.TryCreateRootExecution(
        normal.Id, normal.ConnectionId, "chat_shell", "manual", null,
        "shell test", emptyEnvironment, normal.Snapshot)
        ?? throw new InvalidOperationException("Shell test root execution was not admitted.");
    root = store.TryClaimNextQueuedExecution()
        ?? throw new InvalidOperationException("Shell test root execution did not start.");

    var simple = await interpreter.InterpretAsync(
        root, normal, "msg-simple", "<SH>\necho MEZHS_SHELL_OK\n</SH>", CancellationToken.None);
    Assert(simple.Error is null && simple.Results.Count == 1 && simple.Results[0].Succeeded,
        $"Simple shell command failed: {simple.Error ?? simple.Results.FirstOrDefault()?.Error}");
    var simpleChild = executor.List("chat_shell").Single(record =>
        record.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == simple.Results[0].ExecutionId);
    Assert(simpleChild.TriggerMessageId == "msg-simple" && simpleChild.CommandIndex == 0,
        "Executor shell execution did not persist message/index identity.");
    Assert(simpleChild.Command == "\necho MEZHS_SHELL_OK\n", "Shell command text was rewritten before persistence/execution.");
    Assert(simpleChild.ParentExecutionId == root.ExecutionId && simpleChild.CorrelationId == root.CorrelationId,
        "Executor shell execution lost Agent causal identity.");

    var outputText = "echo KEEP1\necho DROP\necho KEEP2\necho KEEP3\necho KEEP4";
    var selectionCommand = $"<SH regex=\"KEEP\" limit=\"2\" limitStart={{1}} limitEnd={{1}}>{outputText}</SH>";
    var selected = (await interpreter.InterpretAsync(root, normal, "msg-selection", selectionCommand, CancellationToken.None)).Results.Single();
    Assert(selected.Succeeded && selected.FilteredLineCount == 1 && selected.AbbreviatedLineCount == 2 &&
           selected.Output!.Contains("KEEP1") && selected.Output.Contains("KEEP4") && !selected.Output.Contains("KEEP2"),
        "Combined SH filtering and abbreviation failed.");
    var recorded = executor.List("chat_shell").Single(r => r.TriggerMessageId == "msg-selection");
    Assert(recorded.Result!.Contains("DROP") && recorded.Result.Contains("KEEP2") && recorded.Status == ExecutionStatus.Completed,
        "Selection changed durable evidence.");
    var recovered = (await interpreter.InterpretAsync(root, normal, "msg-selection", selectionCommand, CancellationToken.None)).Results.Single();
    Assert(recovered == selected && executor.List("chat_shell").Count(r => r.TriggerMessageId == "msg-selection") == 1,
        "Recovery changed selection or repeated execution.");
    var selectionPrompt = promptBuilder.BuildCommandResults([selected], normal).Content;
    Assert(selectionPrompt.Contains("filteredLineCount") && selectionPrompt.Contains("abbreviatedLineCount") &&
           selectionPrompt.Contains("retrieveFullRecord") && selectionPrompt.Contains("Mezhs.Executor.dll"),
        "Selection metadata or deployed retrieval guidance missing.");
    var configured = new PolicyLimitsSettings(new Configuration("commandTimeoutSeconds: 7\ncommandOutputLimit: 2\ncommandOutputLimitStart: 10\ncommandOutputLimitEnd: 10\ncommandOutputRegex: KEEP"));
    Shell.ValidateDefaults(configured);
    var directShell = new Shell(executor, AgentOptions.Workspace.FullName);
    var configuredResult = await directShell.ExecuteAsync(new Mezhs.Agent.Commands.ExecutionContext(root, "msg-configured", 0), outputText, null, configured, CancellationToken.None);
    Assert(configuredResult.Succeeded && configuredResult.FilteredLineCount == 1 && configuredResult.AbbreviatedLineCount == 2, "Policy output defaults were not applied.");
    var retrievalOverrides = new Dictionary<string, string> { ["limit"] = "0", ["regex"] = "" };
    var retrievalPath = typeof(ExecutorApplication).Assembly.Location;
    var retrievalCommand = OperatingSystem.IsWindows() ? $"dotnet \"{retrievalPath}\" Get {recorded.Id}" : $"dotnet '{retrievalPath}' Get {recorded.Id}";
    var full = await directShell.ExecuteAsync(new Mezhs.Agent.Commands.ExecutionContext(root, "msg-retrieval", 0), retrievalCommand, retrievalOverrides, configured, CancellationToken.None);
    Assert(full.Succeeded && full.FilteredLineCount is null && full.AbbreviatedLineCount is null && full.Output!.Contains("DROP") && full.Output.Contains("KEEP2") && executor.List("chat_shell").Count(r => r.TriggerMessageId == "msg-selection") == 1, "Executor Get did not retrieve complete durable evidence without replay.");
    foreach (var (attributes, expectedAbbreviated, expectedFiltered) in new (string, int?, int?)[]
    {
        ("limit={1}", 4, null),
        ("limit={5}", null, null),
        ("limit={2} limitStart={0} limitEnd={0}", 5, null),
        ("regex=\"NO_MATCH\"", null, 5),
        ("limit={0}", null, null)
    })
    {
        var preview = (await interpreter.InterpretAsync(root, normal, Guid.NewGuid().ToString(), $"<SH {attributes}>{outputText}</SH>", CancellationToken.None)).Results.Single();
        Assert(preview.Succeeded && preview.AbbreviatedLineCount == expectedAbbreviated && preview.FilteredLineCount == expectedFiltered, $"Selection edge case failed: {attributes}");
    }
    foreach (var invalidDefault in new[] { "commandOutputLimit: -1", "commandOutputLimitStart: -1", "commandOutputLimitEnd: -1", "commandOutputRegex: '['" })
    {
        try { Shell.ValidateDefaults(new PolicyLimitsSettings(new Configuration(invalidDefault))); throw new Exception("Invalid policy default accepted."); }
        catch (ArgumentException) { }
    }

    var invalidValues = new[] { "unknown={1}", "Timeout={1}", "timeout={0}", "limit=\"-1\"",
        "limit=\"1.5\"", "limit=\"2147483648\"", "limit=\"\"", "regex=\"[\"", "limit={1} limitStart={1} limitEnd={1}" };
    var invalidIndex = 0;
    foreach (var attr in invalidValues)
    {
        var messageId = $"msg-invalid-{invalidIndex++}";
        var invalid = await interpreter.InterpretAsync(root, normal, messageId, $"<SH {attr}>echo NEVER</SH>", CancellationToken.None);
        Assert(invalid.Error is null && invalid.Results.Count == 1 && !invalid.Results[0].Succeeded && invalid.Results[0].ExecutionId is null &&
               !executor.List("chat_shell").Any(r => r.TriggerMessageId == messageId), $"Invalid parameter started a shell: {attr}");
    }
    var sequential = await interpreter.InterpretAsync(root, normal, "msg-sequential-invalid",
        "<SH>echo FIRST</SH><SH unknown={1}>echo NEVER</SH><SH>echo LAST</SH><DONE>", CancellationToken.None);
    Assert(sequential.Results.Count == 3 && sequential.Results[0].Succeeded && !sequential.Results[1].Succeeded && sequential.Results[2].Succeeded &&
           executor.List("chat_shell").Where(r => r.TriggerMessageId == "msg-sequential-invalid").Select(r => r.CommandIndex).Order().SequenceEqual(new int?[] { 0, 2 }),
        "SH parameter rejection changed sequential execution slots.");

    var duplicate = await interpreter.InterpretAsync(
        root, normal, "msg-duplicate",
        "<SH>\necho DUPLICATE_OK\n</SH>\n<SH>\necho DUPLICATE_OK\n</SH>",
        CancellationToken.None);
    Assert(duplicate.Error is null && duplicate.Results.Count == 2 && duplicate.Results.All(result => result.Succeeded),
        "Duplicate shell commands did not both execute.");
    var duplicateChildren = executor.List("chat_shell")
        .Where(record => record.TriggerMessageId == "msg-duplicate")
        .OrderBy(record => record.CommandIndex)
        .ToArray();
    Assert(duplicateChildren.Length == 2 && duplicateChildren[0].CommandIndex == 0 && duplicateChildren[1].CommandIndex == 1,
        "Identical commands are not durably distinguishable by command index.");
    Assert(duplicateChildren.All(record => record.Command == "\necho DUPLICATE_OK\n"),
        "Duplicate command identity depends on rewriting command text.");

    var multilineText = OperatingSystem.IsWindows()
        ? "echo MULTILINE_A\necho MULTILINE_B\nexit /b 9"
        : "echo MULTILINE_A\necho MULTILINE_B\nexit 9";
    var multiline = await interpreter.InterpretAsync(
        root, normal, "msg-multiline", $"<SH>\n{multilineText}\n</SH>", CancellationToken.None);
    Assert(multiline.Error is null && multiline.Results.Count == 1 && !multiline.Results[0].Succeeded && multiline.Results[0].ExitCode == 9,
        "Multiline shell command lost its final nonzero exit code.");
    Assert(multiline.Results[0].Output?.Contains("MULTILINE_A", StringComparison.Ordinal) == true &&
           multiline.Results[0].Output?.Contains("MULTILINE_B", StringComparison.Ordinal) == true,
        "Multiline shell output was truncated.");

    const string unicodeText = "āčēģīķļņšūž ✓";
    var unicode = await interpreter.InterpretAsync(
        root, normal, "msg-unicode", $"<SH>\necho {unicodeText}\n</SH>", CancellationToken.None);
    Assert(unicode.Error is null && unicode.Results.Single().Succeeded &&
           unicode.Results.Single().Output?.Contains(unicodeText, StringComparison.Ordinal) == true,
        $"Unicode shell output was corrupted: {unicode.Results.FirstOrDefault()?.Output}");

    var timeoutRoot = store.TryCreateRootExecution(
        timeoutPolicy.Id, timeoutPolicy.ConnectionId, "chat_timeout", "manual", null,
        "timeout test", emptyEnvironment, timeoutPolicy.Snapshot)
        ?? throw new InvalidOperationException("Timeout root execution was not admitted.");
    timeoutRoot = store.TryClaimNextQueuedExecution()
        ?? throw new InvalidOperationException("Timeout root execution did not start.");
    var timeoutText = OperatingSystem.IsWindows()
        ? "echo BEFORE_TIMEOUT & ping -n 6 127.0.0.1 >nul"
        : "echo BEFORE_TIMEOUT; sleep 5";
    var started = DateTimeOffset.UtcNow;
    var timedOut = await interpreter.InterpretAsync(
        timeoutRoot, timeoutPolicy, "msg-timeout", $"<SH>\n{timeoutText}\n</SH>", CancellationToken.None);
    var elapsed = DateTimeOffset.UtcNow - started;
    Assert(timedOut.Error is null && timedOut.Results.Count == 1 && !timedOut.Results[0].Succeeded,
        "Timed-out command did not return failed command evidence.");
    Assert(timedOut.Results[0].Error?.Contains("timed out after 1 seconds", StringComparison.Ordinal) == true,
        $"Timed-out command returned the wrong error: {timedOut.Results[0].Error}");
    Assert(elapsed < TimeSpan.FromSeconds(4), $"Configured timeout was not enforced promptly: {elapsed}.");
    var timeoutChild = executor.List("chat_timeout").Single();
    Assert(timeoutChild.Status == ExecutionStatus.TimedOut, "Timed-out shell was not persisted by Executor as TimedOut.");
    Assert(timeoutChild.Result?.Contains("BEFORE_TIMEOUT", StringComparison.Ordinal) == true,
        "Partial shell output was returned transiently but not persisted with timeout evidence.");
    var longer = (await interpreter.InterpretAsync(timeoutRoot, timeoutPolicy, "msg-longer",
        $"<SH timeout={{10}}>{timeoutText}</SH>", CancellationToken.None)).Results.Single();
    Assert(longer.Succeeded && executor.List("chat_timeout").Single(r => r.TriggerMessageId == "msg-longer").TimeoutSeconds == 10,
        "Explicit longer timeout did not override policy.");
    var shorter = (await interpreter.InterpretAsync(root, normal, "msg-shorter",
        $"<SH timeout={{1}}>{timeoutText}</SH>", CancellationToken.None)).Results.Single();
    Assert(!shorter.Succeeded && executor.List("chat_shell").Single(r => r.TriggerMessageId == "msg-shorter").Status == ExecutionStatus.TimedOut,
        "Explicit shorter timeout did not override policy.");
}
finally
{
    SqliteConnection.ClearAllPools();
    DeleteDatabase(agentPath);
    DeleteDatabase(executorPath);
}

Console.WriteLine("PASS: typed policy rules, structured actions, immutable completion evidence, durable Agent queue serialization, Executor command identity, shell fidelity, Unicode, and timeout behavior are correct.");

static void DeleteDatabase(string path)
{
    File.Delete(path);
    File.Delete(path + "-shm");
    File.Delete(path + "-wal");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
'@ | Set-Content -LiteralPath (Join-Path $temp 'Program.cs') -Encoding UTF8

    dotnet run --project (Join-Path $temp 'Test.csproj') -c Release -- $configPath (Join-Path $PSScriptRoot "mezhs.agent.core.test.yaml")
    if ($LASTEXITCODE -ne 0) { throw "Policy/shell behavior test failed with exit code $LASTEXITCODE." }
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
