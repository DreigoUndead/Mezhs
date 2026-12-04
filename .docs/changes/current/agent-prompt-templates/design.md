# Design

## Structural changes

File: src/Mezhs.Agent.Api/Configuration/AgentOptions.cs (AgentRuntimeMessages, line 34)

- Add: [Required] public string? Initial { get; init; } // Initial message framing.
- Add: [Required] public string? PolicyInstructions { get; init; } // Policy instructions heading and text.
- Add: [Required] public string? MissingPolicyError { get; init; } // Default correction error.
- Add: [Required] public string? TruncationNotice { get; init; } // Output truncation notice.
- Add: [Required] public string? CompletionGuidance { get; init; } // Guidance for each policy that requires DONE.

File: src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs

- Mod: public AgentPrompt BuildInitial(ExecutionRecord execution, PolicyContext policy, bool includePolicyInstructions) // Select initial template and insert executionId, bootstrap and task.
- Mod: public AgentPrompt BuildPolicyCorrection(string? error, PolicyContext policy) // Select configured error fallback only when error is null.
- Mod: public AgentPrompt BuildCommandCorrection(string error, PolicyContext policy) // Use the common formatter.
- Mod: public AgentPrompt BuildCommandResults(IReadOnlyList<Result> results, PolicyContext policy) // Insert continuation and JSON in one pass. Pass the configured truncation notice to Truncate.
- Mod: private string BuildBootstrap(PolicyContext policy) // Select policyInstructions template. Keep optional shell context and protocolIntro. Format shell and timeout in one pass.
- Mod: private static string WithCompletionGuidance(string message, PolicyContext policy) // Append formatted completionGuidance only when RequireDone is true.
- Mod: private static string Truncate(string value, string notice) // Keep the 16000 character limit. Append the configured notice only when output exceeds the limit.
- Mod: private static string Format(string template, params (string Name, string Value)[] values) // Replace known placeholders in the original template in one pass. Do not scan inserted text.

File: agent.yaml

- Add: messages.initial // Existing initial framing with {executionId}, {bootstrap}, {task}.
- Add: messages.policyInstructions // Existing heading and {instructions}.
- Add: messages.missingPolicyError // Existing null-error fallback text.
- Add: messages.truncationNotice // Existing truncation notice without the leading separator newline.
- Add: messages.completionGuidance // Existing completion guidance with {done} resolved from Registry.

File: tests/policy-decoder.ps1

- Mod: existing generated C# probe // Test new global fields, all policy overrides, default prompt parity, optional bootstrap, literal placeholder input, custom RequireDone policies, error fallback, truncation boundary, missing required fields, explicit config migration and snapshot contents. Keep existing enforcement assertions.

File: tests/mezhs.agent.test.yaml

- Add: five required message fixture keys // Keep explicit test configuration valid.

File: tests/agent-cancel-recovery.ps1

- Mod: existing AgentRuntimeMessages initializer // Supply five new fields to direct construction fixture.

File: .docs/specifications/current/agent-runtime.md

- Mod: message configuration contract // Document eleven fields, allowed placeholders, nonrecursive replacement, RequireDone selection and explicit config migration. Clarify recorded snapshot versus restart behavior.

## Logical flow

Configuration: existing YAML merge -> existing recursive validation -> existing policy compilation -> effective messages in PolicySettings and recorded snapshot.

Keep all default prose identical to the existing builder. Use YAML scalar chomping and explicit separators to preserve existing default line breaks. Do not trim the execution task or command error. Preserve the existing trimming of continuation text and final continuation/result message. Do not add a trailing newline to initial framing. Preserve configured correction template whitespace.

Initial: Format(messages.Initial, (executionId, execution.ExecutionId), (bootstrap, includePolicyInstructions ? BuildBootstrap(policy) : empty), (task, execution.Request)). Names in this fragment identify literal placeholder keys. Task input is opaque. Preserve OriginForExecution.

Bootstrap: format policyInstructions with instructions after the existing OS substitution only when ModelInstructions is not blank. Format shellContext with shell and timeout only when ShellAllowed. Keep the existing bootstrap separators and protocolIntro. Do not run substitutions on the composed bootstrap again.

Continue: keep BuildContinue and its call to WithCompletionGuidance. If RequireDone is false, return trimmed message. Otherwise append a newline and the configured completionGuidance with done from Registry. Keep execution completion distinct from task success and preserve blocker guidance.

Results: serialize existing payload, including truncated output and unchanged error. Format commandResults with continue (trimmed policy continuation) and json in one pass. Then call WithCompletionGuidance on the complete message. This retains guidance even for a custom commandResults template without a continue placeholder. Keep command-result origin.

Corrections: substitute error in the original template. For policy correction use MissingPolicyError only for null input. Keep agent-runtime origin.

Formatter: use a single Regex.Replace match evaluator over original template tokens (identifier within braces); match names with ordinal comparison. Return the supplied value for each known token; leave unknown tokens unchanged. Do not use a general template engine or recursively expand replacement values. Test adjacent/repeated tokens and literal task, continuation, error, and JSON tokens.

Truncation: if output length exceeds MaxCommandResultCharacters, return first MaxCommandResultCharacters plus newline plus configured notice. Otherwise return input unchanged. Do not interpret the notice or result text as a template.

## Compatibility and owner decision

Normal startup merges agent.override.yaml onto committed agent.yaml and inherits the new fields. Explicit --config uses only the supplied file. YamlModelMapper validates Required attributes in effective policy messages. Older standalone files without the five fields will fail validation. Recommend a documented explicit migration: copy the five new keys from the shipped sample; preserve personal overrides. Do not introduce fallback prose in C# or change explicit file loading. Owner must approve this migration before Development. If backward compatibility without migration is required, revise the design before implementation.

PolicyDecoder already merges messages and serializes effective settings. No change required. Existing stored snapshots are evidence; AgentWorker resolves the current registry policy by execution.PolicyId, including recovered executions. AgentRecoveryState does not restore snapshot settings. No snapshot schema migration is necessary. Preserve recorded snapshots and test recovery with the old snapshot format and migrated configuration. Do not claim immutable policy restoration across restarts or change recovery semantics in this task.

PolicyDecoder.CompileModelInstructions also contains protocol prose. Keep it unchanged: separate producer outside current approved scope. Keep policy enforcement, command grammar, shell permissions, origins and trust guidance unchanged.

## Verification

Extend existing probes, including exact normalized default prompt comparisons with pre-change expected text and both includePolicyInstructions branches. Test new-field overrides and inheritance, old explicit file rejection and successful migration, snapshot recording and recovery, generic and custom DONE-required continuation/result behavior, null versus empty error, output lengths 15999/16000/16001, and exact JSON content after parsing. Run Release build, existing policy decoder and cancellation/recovery probes, relevant Agent automated tests, then isolated live Agent verification per project Testing override. Escalate blockers. No production changes in Design.

## Change summary

- Affected implementation files: 3 (2 C#, 1 YAML).
- Affected verification and documentation files: 4.
- Added production elements: 10 (5 properties, 5 YAML keys).
- Modified production elements: 8 existing builder methods.
- Removed production elements: 0 declarations; remove five inline prose fragments.
- New classes, services, dependencies and public methods: 0.
