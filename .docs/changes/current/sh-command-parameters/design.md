# Design

Baseline: main at 1895d378af7abbfd7754130be37545d48dad8b19.
The operating branch has no production-code changes relative to this revision.
Use the specification in this directory. Do not use the old branch design.

## Structural changes

File: src/Mezhs.Api/RichUi/RichTagRegistry.cs

Add: RichAttributeKind (Quoted, Number, Boolean, Structured, Flag) // Identify the existing attribute value forms without another parser.
Mod: RichTagContent // Include a host-only map of attribute names to their value kinds. Keep the existing string Parameters map for UI handlers.

File: src/Mezhs.Api/RichUi/RichDocumentParser.cs

Mod: TryParseAttributes, DispatchTag, DispatchDirectHandlers // Record the value kind in the existing attribute reader and pass it to both dispatch paths. Keep the existing grammar, bounds, duplicate detection and UI attribute values.
Mod: AddCommandCandidate // Accept optional validated attribute data for a host candidate.

File: src/Mezhs.Api/RichUi/RichParseResult.cs

Mod: RichCommandCandidate // Add optional attribute values and kinds. Use null for candidates without attributes. Keep host candidates out of the frontend document.

File: src/Mezhs.Agent.Api/Commands/Registry.cs

Mod: Collect // Forward SH attributes to the host candidate. Continue to reject attributes on ATTACH and DONE, and self-closing host commands. Do not validate SH parameter values here. Keep the existing definitions, body matching and eligibility rules.

File: src/Mezhs.Agent.Api/Commands/CommandBatchAdapter.cs

Mod: Command // Add optional candidate attribute data; retain the plain two-argument construction.
Mod: Parse // Copy attributes with the existing body and source span handling. Keep whole-batch structural validation and DONE sequencing.

File: src/Mezhs.Agent.Api/Commands/ShellParameters.cs (new)

Add: ShellParameters(int TimeoutSeconds, int Limit, int LimitStart, int LimitEnd, Regex? Filter) // Effective values for one execution.
Add: Resolve(optional command attributes, PolicyLimitsSettings defaults) // Check the five supported names, value kinds, ranges, regex syntax and preview compatibility. Return effective values or a parameter error before shell launch.
Add: ValidateFilter(string? pattern) // Construct the bounded regex; share the validation with policy compilation.

File: src/Mezhs.Agent.Api/Policy/PolicyModels.cs

Mod: PolicyLimitsSettings.CommandTimeoutSeconds // Change the missing-value fallback from 120 to 60; retain the existing positive ushort configuration contract.
Add: PolicyLimitsSettings.CommandOutputLimit (int, default 0)
Add: PolicyLimitsSettings.CommandOutputLimitStart (int, default 10)
Add: PolicyLimitsSettings.CommandOutputLimitEnd (int, default 10)
Add: PolicyLimitsSettings.CommandOutputRegex (string?, default null)
 // Read through the existing Configuration container. Numeric output values must be nonnegative. Preserve an empty regex string as no filter.

File: src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs

Mod: Compile // Validate the configured output defaults and regex during policy compilation. Include defaults in the existing policy snapshot. Do not change authorization or completion rules.
Mod: CompileModelInstructions // Describe SH parameters, exact supported attribute names, precedence, current effective policy defaults, result selection, and full-record retrieval. Keep opaque shell body guidance.

File: src/Mezhs.Agent.Api/Commands/Interpreter.cs

Mod: ExecutionContext // Remove Timeout. Keep the parent execution, trigger message ID and command index. SH parameters own the effective timeout; attachment staging does not need it.
Mod: InterpretAsync // Carry SH attributes through the existing whole-batch structural/policy validation. Resolve them at the shell's execution slot. Return a failed command Result for a semantic parameter error without calling Executor. Keep the slot index and continue the existing command order.
Mod: Result // Add optional output selection information (filtered line count, abbreviated line count, selection warning and full-record retrieval guidance). Leave existing fields and their meaning unchanged.

File: src/Mezhs.Agent.Api/Commands/Shell.cs

Mod: ExecuteAsync // Accept resolved SH parameters. Pass the effective timeout to ExecutorService.Execute. Keep the existing child environment handling. ExecutorRunner already sets MEZHS_EXECUTOR_STORAGE to its store path for each child shell. Preserve the existing command identity and workspace. After WaitAsync returns, select only the output sent in the Result. Do not modify the Execution object or store.

File: src/Mezhs.Agent.Api/Commands/ShellOutputSelection.cs (new)

Add: Select(string? output, ShellParameters parameters, CancellationToken cancellationToken) // Filter and abbreviate the durable result for Agent delivery only. Return selected text and optional selection information. Never start, restart or modify an Executor execution.

File: src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs

Mod: BuildCommandResults // Add optional selection information to the model result JSON; omit it when there is no selection change or warning. Keep the original result fields and the independent 16,000-character output truncation. Place omitted-line counts and retrieval guidance outside the potentially truncated output field.
Mod: BuildBootstrap (if necessary for effective policy guidance) // Keep the existing message-template contract and show the timeout as a default, not a fixed limit.

File: agent.yaml

Mod: messages.shellContext // Identify the configured timeout as the default. Preserve both shipped policies' explicit commandTimeoutSeconds: 120. Optional new policy keys use the documented defaults when absent.
Mod: messages.commandResults or authoritative protocol guidance // Explain that selection information is runtime data, that the complete result remains in Executor history, and that prompt truncation can also occur during retrieval. Do not add a competing prompt-template loader.

File: instructions.yaml

Mod: texts.mezhs_default // Keep the plain command example valid and reference the authoritative policy protocol for optional parameters. Do not duplicate its parameter rules.

Files: .docs/architecture/AgentToolsAndCommandProtocol.md, AgentRuntime.md, ExecutorRuntime.md, ExecutorCli.md, AgentRecovery.md

Mod: Relevant contract sections // Document the SH parameters, two validation stages, selection ownership, Get invocation and independent prompt safeguard. Preserve existing durable execution and recovery contracts. Update SupportedRichUi.md or SecurityBoundaries.md only if an affected statement needs correction.

Files: tests/agent-protocol-result.ps1, tests/policy-decoder.ps1

Mod: Existing parser and policy/interpreter regression probes // Add parameter tests at their respective boundaries. Replace assertions that treat a syntactically valid unsupported SH parameter as a whole-document syntax error; retain whole-batch rejection tests for malformed attributes, duplicate attributes, non-SH attributes and denied commands.
Mod: tests for missing/null timeout settings // Expect 60 only when no configured timeout exists. Preserve configured timeout assertions.

Files: tests/agent-cancel-recovery.ps1, tests/agent-executor-evidence.ps1, tests/executor-lifecycle.ps1

Mod: Relevant recovery and evidence scenarios // Verify output selection, identity, timeout, Get and non-replay. Keep Executor CLI and lifecycle compatibility tests. Extend existing probes instead of creating a second execution framework.

No change to the Executor service, Runner, SQLite schema, CLI signature or public execution records is required. No new executable command is required. The Core UI-only parser catalog does not gain SH registration.

## Logical flow

### Command attributes and admission

The shared parser remains the only structural parser. Its existing
attribute reader recognizes quoted text and bounded literals. Carry
the value kind with the host candidate; do not parse tag text again.

```text
<SH timeout="180" limit="30" limitStart="5" limitEnd="5" regex="ERROR|WARN">shell text</SH>
<SH timeout={180}>shell text</SH>
<SH limit="0" regex="">shell text</SH>
```

Parameter names are exact (ordinal). The supported numeric forms are
quoted decimal integers and existing numeric literals that normalize
to decimal integers. Reject negative, fractional, overflowing, empty,
flag, Boolean and structured values. Timeout must be greater than zero;
other numeric values can be zero. Use nonnegative Int32 for line
counts and positive Int32 seconds for explicit timeout, as required by
the Executor interface. Regex must be quoted text, including an empty
string. Its content is the parser's existing literal text; do not add
a second escaping grammar.

The existing parser still rejects malformed and duplicate attributes,
unsafe presentation attributes and invalid non-literal expressions at
the structural boundary. An incomplete opener remains inert as before.
A syntactically valid SH candidate with an unknown name or invalid
parameter value is a command-level error.

```text
parse document and collect eligible host candidates
validate whole batch: structure, command bodies, DONE, authorization
if invalid: return correction; launch no commands
for each executable slot in original order:
    if SH:
        resolve and validate parameters
        if invalid:
            add failed Result with parameter error, no execution ID
        else:
            execute/wait using this slot's original identity
    else:
        stage attachments as before
    advance original executable index even on command-level failure
apply existing completion rules
```

Keep direct children of a root escape eligible and all other nested
command-like text inert. Keep shell content opaque and unchanged.
A parameter does not grant authorization. A failed parameter result
prevents same-turn DONE success under the existing result rule.
Later commands follow existing sequential failure behavior.
Do not catch cancellation as a validation or selection error.

### Effective parameters

```text
timeout = explicit.timeout ?? policy.commandTimeoutSeconds ?? 60
limit   = explicit.limit ?? policy.commandOutputLimit ?? 0
start   = explicit.limitStart ?? policy.commandOutputLimitStart ?? 10
end     = explicit.limitEnd ?? policy.commandOutputLimitEnd ?? 10
pattern = explicit.regex if present else policy.commandOutputRegex
filter  = none if pattern is null or empty else validated regex
```

Retain presence information for start, end and regex. If limit is zero,
do not abbreviate; preview counts do not restrict output. Otherwise,
reserve the explicitly supplied preview counts first. Reject an
explicit count or sum of explicit counts greater than limit, using
overflow-safe arithmetic. Use remaining capacity for implicit counts.
If both counts are implicit and their sum exceeds limit, allocate
approximately half to each (extra line to start), cap each at its
default, then allocate unused capacity to the other up to its default.
If only one count is implicit, cap it at remaining capacity.
Do not increase a preview above its requested/default count.

The regex uses .NET culture-invariant matching, with a 2,048-character
pattern bound (also applies to policy defaults), a finite per-match
timeout (100 ms) and a total selection time budget (1 second for regex
evaluation, checked between matches). Do not use compiled regex
generation. A malformed pattern is a parameter error before launch.
If evaluation exceeds either time bound after execution, stop filtering,
return the original output with a separate selection warning, and keep
the actual execution status and ID. Do not return partially filtered
output as a complete result.

### Durable execution and selection

```text
id = ExecutorService.Execute(originalBody, workspace, timeout, environment)
execution = await ExecutorService.WaitAsync(id, cancellationToken)
selection = Select(execution.Result, effectiveParameters, cancellationToken)
return Result(execution.Id, execution.Status == Completed,
              execution.ExitCode, selection.Text, execution.Error,
              selection.Information)
```

The unique identity remains ChatId + TriggerMessageId + CommandIndex.
The Executor already stores timeout, complete captured Result, Error,
Status and ExitCode; its runtime owns timeout enforcement. The unique
identity returns the existing record on recovery, without starting a
second process. Reparse the same assistant message and apply the same
selection to the durable terminal result. With unchanged policy
configuration this gives the same selection; do not introduce new
policy-snapshot or restart semantics. Cancellation and restart lineage
remain under existing ownership.

Operate on the recorded combined output, including stdout/stderr
labels, rather than recapturing streams. Split CRLF, LF and CR into
logical lines. Empty input has no lines; keep interior empty lines.
A terminal line separator does not add a synthetic empty line. If no
selection changes the output, return the original string unchanged.
When output changes, join retained lines with the host newline.

```text
if filter exists:
    retain matching lines in original order
    filteredCount = originalCount - selectedCount
if limit > 0 and selectedCount > limit:
    retain first start and last end lines
    abbreviatedCount = selectedCount - start - end
else:
    retain all selected lines
return text and nonzero counts, if any
```

The preview never overlaps because start + end <= limit < selectedCount.
Zero previews return no retained lines and a nonzero omitted count.
The omitted count is metadata, not one of the selected output lines.
Keep regex-filtered and line-abbreviated counts distinct. If filtering
returns no matches, report the count even if the output field is null.
The durable error and exit code are never filtered.

### Full-record retrieval

Give the Agent the existing integer execution ID and an actual
invocation of Executor Get, using the deployed Executor assembly
location (the same assembly that ExecutorRuntimeLauncher uses), for
example with shell-appropriate quoting:

```text
<SH limit="0" regex="">dotnet "actual/path/Mezhs.Executor.dll" Get 123</SH>
```

ExecutorRunner sets MEZHS_EXECUTOR_STORAGE to the active store path
when it starts each child shell. Reuse this behavior without setting
the variable in Agent code. The result guidance must supply the actual assembly path
and ID, not rely on an unverified PATH alias or working-directory
layout. Do not infer retrieval from arbitrary shell-body text or bypass
SH policy. A Get call is an ordinary authorized SH action and reads
the existing Executor record. It can create a new record for the Get
action itself, but must not execute or restart the original command.
The explicit zero limit and empty regex disable inherited selection.
The existing character cap still applies to the model result; for
large records use existing shell tools to inspect relevant portions of
the retrieved record. Do not claim that Get bypasses the cap.

### Verification

- Test exact threshold, zero limit, small limits, explicit zero counts,
  nonoverlap, regex-first order, zero matches, CRLF/LF/CR, blank lines,
  empty output, and independent character truncation.
- Test unsupported names, type/range errors, invalid patterns, duplicate
  and malformed syntax, parameterized ATTACH/DONE, denied SH and
  inert nesting. Verify direct-root escape and source/body fidelity.
- Test successful, rejected, and successful commands in one batch;
  inspect original slot indices, no invalid-command Executor row,
  no replay, and DONE completion behavior. Test plain SH compatibility.
- Test default 60, configured 120 or another value, shorter and longer
  explicit timeouts, failed/nonzero exit, bounded regex evaluation,
  cancellation, recovery after durable launch and output parity.
- Test actual Get from a separately configured isolated instance,
  with policy filtering and abbreviation enabled; explicit overrides
  return the original full record before prompt truncation. Verify
  durable Result, Error, Status, ExitCode and original execution count.
- Run Release build and the relevant existing Agent, policy, parser,
  Executor and architecture regression suites. Execute isolated live
  Agent scenarios at the candidate revision during Testing. Record the
  actual results and any untested areas.

## Change summary

- Affected files: shared parser host data (3); Agent commands (6,
  including 2 new helpers); policy (2); prompt builder (1); configuration
  and instructions (2); affected documentation and existing regression
  scripts identified above.
- Added elements: attribute value kind, effective SH parameters and
  resolver, selection helper, four policy defaults, optional result
  selection information.
- Modified elements: existing host candidate, command adapter,
  registration, interpreter, shell, policy compiler and result prompt.
- Removed elements: unconditional rejection of all SH attributes and
  the fixed per-batch SH timeout and the Timeout member of the shared
command execution context. No existing command or public Executor
  interface is removed.
