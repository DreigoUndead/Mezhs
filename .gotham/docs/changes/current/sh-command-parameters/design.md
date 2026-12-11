# Design

Baseline: origin/main at e9e45cb7dc610229f8f631ce18dd76ba753da578. Synchronize the task branch with current main before implementation; preserve current project configuration and workflow.
Use the specification in this directory. Do not use the old branch design.

## Structural changes

File: src/Mezhs.Api/RichUi/RichParseResult.cs

Mod: RichCommandCandidate // Add an optional parameter dictionary of the existing string value type.

File: src/Mezhs.Api/RichUi/RichDocumentParser.cs

Mod: AddCommandCandidate // Accept the existing parsed parameter dictionary and forward it to the host candidate. Do not change attribute parsing, dispatch, UI projection, eligibility or the frontend document.

File: src/Mezhs.Agent.Api/Commands/Registry.cs

Mod: CommandDefinition // Keep the existing name, form and behavior metadata. Do not add a parameter-permission flag.
Mod: All // Keep the existing registrations. Parameter transport is generic and is not configured per command.
Mod: Collect // Forward content.Parameters for every registered command candidate. Represent an empty map as null so commands without parameters preserve existing record behavior. Do not reject or gate parameters by command name. Keep the existing structural tag and body validation.

File: src/Mezhs.Agent.Api/Commands/CommandBatchAdapter.cs

Mod: Command // Add the existing normalized parameter dictionary as an optional value. Use null when no parameters are present so existing two-argument construction and record equality remain valid.
Mod: Parse // Forward non-empty candidate parameters unchanged without interpreting or filtering them. Preserve null for a command without parameters.

File: src/Mezhs.Agent.Api/Commands/Interpreter.cs

Mod: ExecutionContext // Remove Timeout. Keep only execution identity, trigger message ID and command index. Do not pass the full PolicyContext through shared handler context.
Mod: InterpretAsync // Carry the generic Command through whole-batch validation and pass its body and parameter dictionary to the existing command handler at the original execution slot. Pass policy.Settings.Limits only to Shell; do not pass the full PolicyContext through shared handler context or to attachment staging. Do not interpret or reject parameters in Interpreter. Keep existing behavior dispatch, authorization, attachment staging and completion rules.
Mod: Result // Add optional output-selection counts and a selection warning. Keep the existing result fields. AgentPromptBuilder generates full-record retrieval guidance.

File: src/Mezhs.Agent.Api/Commands/Shell.cs

Mod: ExecuteAsync // Accept the command parameter dictionary and PolicyLimitsSettings in addition to the body and execution context. Resolve and validate SH parameter names and values using the supplied limits. Return a failed Result without starting the Executor when an SH parameter is invalid or unsupported. Execute the body with the effective timeout and select the output delivered to the Agent after the Executor returns. Keep these operations in Shell; use private methods if necessary.
Add: ValidateDefaults // Accept PolicyLimitsSettings and validate SH policy defaults using the same numeric and regex rules as command parameters. Policy compilation calls this function.

File: src/Mezhs.Agent.Api/Policy/PolicyModels.cs

Mod: PolicyLimitsSettings.CommandTimeoutSeconds // Change the missing-value fallback from 120 to 60. Keep the positive ushort configuration contract.
Add: PolicyLimitsSettings.CommandOutputLimit (int, default 0)
Add: PolicyLimitsSettings.CommandOutputLimitStart (int, default 10)
Add: PolicyLimitsSettings.CommandOutputLimitEnd (int, default 10)
Add: PolicyLimitsSettings.CommandOutputRegex (string?, default null)
 // Read through the existing Configuration container.

File: src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs

Mod: Compile // Call Shell.ValidateDefaults(settings.Limits) during compilation. Include defaults in the existing policy snapshot.
Mod: CompileModelInstructions // Describe SH parameters, precedence, current defaults, output selection and retrieval. Keep existing policy and opaque shell body guidance.

File: src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs

Mod: BuildCommandResults // Include optional selection information and full-record retrieval guidance outside the output field. Resolve the deployed Executor assembly path with typeof(ExecutorApplication).Assembly.Location and quote it for the host shell. Preserve existing result fields and the independent 16,000-character output truncation.

File: src/Mezhs.Agent.Api/Services/AgentAttachmentStaging.cs

Mod: StageAsync // Accept the generic parameter dictionary and ignore it. Do not add ATTACH parameter semantics.

File: agent.yaml

Mod: messages.shellContext // Describe the configured timeout as a default. Keep the shipped generic and gotham policy timeout values of 120 and their current completion settings.
Mod: messages.commandResults or authoritative protocol guidance // Describe selection information, durable output and the independent prompt truncation safeguard.

File: instructions.yaml

Mod: texts.mezhs_default // Keep the plain command example. Refer to the authoritative policy protocol for optional parameters without duplicating their rules.

Files: .gotham/docs/architecture/AgentToolsAndCommandProtocol.md, AgentRuntime.md, ExecutorRuntime.md, ExecutorCli.md

Mod: Relevant contract sections // Describe parameters, authorization, selection and retrieval. In AgentRuntime.md, distinguish whole-batch structural and policy validation before execution from SH-specific parameter validation at each sequential execution slot. Update other architecture documents only if their existing contracts need correction. AgentRecovery.md is a preserved historical design record, not a current contract; do not modify it.

Files: tests/agent-protocol-result.ps1, tests/policy-decoder.ps1

Mod: Existing parser and policy/interpreter regression probes // Verify parameter forwarding, SH validation, policy defaults and result selection. Preserve malformed syntax, authorization, placement and completion tests. Move the unsupported SH attribute assertion from parser rejection to handler rejection. Align production policy assertions with current generic and gotham configuration; retain DONE-required coverage using an explicit test policy. Do not restore the retired development policy.

Files: tests/agent-cancel-recovery.ps1, tests/agent-executor-evidence.ps1, tests/executor-lifecycle.ps1

Mod: Relevant existing scenarios // Verify execution identity, timeout, durable evidence, retrieval, cancellation and recovery.

No new parser, attribute-kind model, parallel attribute dictionary, command execution framework or SH helper class is necessary. Preserve the existing tag registration and command function association through CommandBehavior. Keep the existing UI behavior: Agent host commands are not serialized into the frontend rich document; Core retains its UI-only catalog. Do not add a new SH UI component in this task.

No change to Executor service, Runner, SQLite schema, CLI signature or public execution records is required.

## Logical flow

### Command delivery

```text
registered tag -> existing parser -> generic command with parameters
              -> whole-batch authorization -> registered command function
              -> Executor -> result
```

The parser already produces a normalized string parameter dictionary.
Pass it unchanged through the host candidate and command. Do not parse
the source again. SH receives the same parameter representation as other
rich tags. Use null for a command without parameters. Registry.Collect converts the parser's empty map to null; non-empty maps pass through unchanged. This preserves existing two-argument Command record construction and equality tests.

```text
<SH timeout="180" limit="30" limitStart="5" limitEnd="5" regex="ERROR|WARN">shell text</SH>
<SH timeout={180}>shell text</SH>
<SH limit="0" regex="">shell text</SH>
```

Keep exact ordinal parameter names. Use the existing parser grammar and
normalized string values. SH validates the resulting values, not the
original attribute form. Numeric parameters must parse as decimal
integers in range; reject empty, negative, fractional, overflowing and
other non-integer values. Regex accepts a valid normalized pattern string
or an empty string. The existing parser normalizes a flag or Boolean to
text (for example true); a regex with that normalized text is a pattern,
not a separate Boolean option. Do not add metadata solely to distinguish
forms that produce the same parameter value.

Keep malformed attributes, duplicate attributes, unsafe presentation
attributes and non-literal expressions at the existing structural
validation boundary. Keep an incomplete opener inert.

Keep direct children of a root escape eligible and other nested
command-like text inert. Keep shell content opaque. Validate the entire
batch and its policy permissions before starting any command. Do not
add per-command parameter permission or generic parameter rejection.
Shell validates its own parameter names and values. ATTACH ignores its
parameter dictionary. DONE remains a bodyless completion marker and
does not interpret its parameter dictionary.

```text
parse document and collect generic commands
validate the whole batch and policy permissions
if invalid: return correction; launch no commands
for each executable slot in original order:
    dispatch the command to its existing function with body,
        parameters and execution context
    pass policy.Settings.Limits only to Shell
    collect the result
    advance the executable index
apply existing completion rules
```

An invalid SH parameter returns a failed command Result with no
execution ID. It does not launch a process. SH-specific parameter
validation occurs when each command reaches its sequential execution
slot; it is not part of whole-batch structural and policy prevalidation.
Therefore, an earlier command may already have completed when a later
SH parameter is rejected. Do not undo or replay earlier commands.
Continue the existing sequential failure behavior. A failed result
prevents same-turn DONE success. Preserve exception and cancellation
handling.

### SH function

```text
Shell.ExecuteAsync(context, body, parameters, limits, cancellationToken):
    resolve and validate SH parameters using PolicyLimitsSettings
    if invalid: return failed Result without execution ID
    id = ExecutorService.Execute(body, workspace, timeout, environment)
    execution = await ExecutorService.WaitAsync(id, cancellationToken)
    select execution.Result for delivery
    return Result with actual ID, status, exit code, output, error
        and optional selection information
```

SH owns all five parameters. Explicit values take precedence over policy
defaults. The configuration supplies built-in defaults when keys are
absent.

```text
timeout = explicit.timeout ?? policy.commandTimeoutSeconds ?? 60
limit   = explicit.limit ?? policy.commandOutputLimit ?? 0
start   = explicit.limitStart ?? policy.commandOutputLimitStart ?? 10
end     = explicit.limitEnd ?? policy.commandOutputLimitEnd ?? 10
pattern = explicit.regex if present else policy.commandOutputRegex
```

Timeout is a positive Int32 number of seconds. Line counts are
nonnegative Int32 values. Reject unsupported SH parameter names and
invalid SH values. Do not apply SH parameter validation to other commands.
An empty regex disables filtering, including an inherited filter.

A zero limit disables line abbreviation. For a nonzero limit, reserve
explicit preview counts first. Reject an explicit count or sum of
explicit counts greater than the limit using overflow-safe arithmetic.
Cap an implicit count at remaining capacity. If both counts are implicit
and their sum exceeds the limit, allocate half to each (extra line to
start), cap at each default, then assign unused capacity to the other up
to its default. Do not increase a preview above its requested count. Policy preview defaults remain implicit for this calculation, including explicitly configured policy values. Validate their individual ranges during policy compilation; do not reject a policy merely because its implicit previews need fitting.
Zero preview counts are valid.

Validate the pattern before launching the shell. Use culture-invariant
.NET regex matching, a 2,048-character pattern bound, a 100 ms per-match
timeout and a one-second total regex evaluation budget checked between
matches. Apply the same pattern validation to policy defaults.
If evaluation exceeds either time bound after execution, return the
original output with a separate selection warning. Preserve actual
execution status and ID. Never return partial filtering as complete.
Check cancellation before and during output selection, including between regex matches. Do not catch cancellation as a validation or selection error.

### Result delivery

Only SH selects the output. Executor retains the complete captured
Result, Error, Status and ExitCode. Do not modify the Execution object
or storage.

Operate on the recorded combined output, including stdout/stderr
labels. Split CRLF, LF and CR into logical lines. Keep interior empty
lines, but do not add a synthetic empty line after a terminal separator.
Empty input has no lines.

```text
if filter exists:
    retain matching lines in original order
    filteredCount = originalCount - selectedCount
if limit > 0 and selectedCount > limit:
    retain first start and last end lines
    abbreviatedCount = selectedCount - start - end
return selected output and nonzero counts
```

Previews do not overlap. Keep filtered and abbreviated counts distinct.
Return the original string unchanged when selection does not change it.
Join changed output with the host newline. Keep omitted counts outside
the output text. Return metadata even when no lines remain. Generate retrieval guidance whenever filtering or abbreviation removes lines. Preserve the existing Succeeded, ExitCode and Error result fields; the complete Executor status remains available in the durable record. Never filter
the durable error or exit code.

The unique execution identity remains ChatId + TriggerMessageId +
CommandIndex. Preserve the existing environment and workspace.
Executor returns the existing record on recovery without starting the
original process again. Reparse the same assistant message and select the
recorded result using the effective policy. With unchanged policy and
successful regex evaluation this gives the same selection. If effective policy changes, do not claim identical selection or timeout behavior. The existing durable execution identity must still prevent relaunch of an already recorded shell action. Do not add
policy snapshot or restart semantics. Preserve cancellation and restart
lineage.

### Full-record retrieval

Give the Agent the existing execution ID and an actual Executor Get
invocation using the deployed Executor assembly location, with
shell-appropriate quoting. AgentPromptBuilder resolves the path from
`typeof(ExecutorApplication).Assembly.Location`; the Agent project
already references the `Mezhs.Console.Executor` project. The namespace is `Mezhs.Console.Executor`; the deployed assembly name remains `Mezhs.Executor.dll`. Do not assume the command working
directory is the application directory or that Executor is on PATH.
For example:

```text
<SH limit="0" regex="">dotnet "actual/path/Mezhs.Executor.dll" Get 123</SH>
```

ExecutorRunner already supplies the active MEZHS_EXECUTOR_STORAGE path
to each child process. Do not set it again in Agent code. Get is an
ordinary authorized SH action. It may create its own execution record
but must not rerun or restart the original command.

The zero limit and empty regex disable inherited selection. The
existing independent model-prompt character safeguard still applies,
including during Get. For larger records, use existing shell tools to
inspect relevant portions of the retrieved record. Supply retrieval
guidance and selection counts outside the truncated output field.

### Verification

- Verify generic parameter forwarding for SH, ATTACH and DONE at root
  and direct-root escape positions without changing UI attributes,
  opaque bodies or source spans.
- Verify all SH parameters alone and together, exact names, invalid
  numeric values and patterns, unknown names, defaults, empty regex,
  zero and small limits, zero previews, nonoverlap and omitted counts.
- Verify normalized literal values, malformed and duplicate attributes,
  ATTACH and DONE parameter forwarding without changed behavior, denied
  commands and inert nesting.
- Verify a successful, invalid and successful SH batch, original slot
  indices, no invalid-command Executor row, no replay and DONE behavior.
- Verify missing timeout default 60, configured 120 or another value,
  shorter and longer explicit timeouts, regex bounds, no matches,
  line endings, empty output, failure evidence and prompt truncation.
- Verify actual Get in a separately configured isolated instance with
  filtering and abbreviation enabled; verify that retrieval guidance
  uses the deployed assembly path and shell-appropriate quoting. Explicit
  overrides return the full existing record before prompt truncation.
  Verify durable output,
  error, status, exit code and original execution count.
- Verify cancellation, recovery after durable launch and output parity.
- Run Release build and relevant existing Agent, policy, parser,
  Executor and architecture suites. Execute isolated live scenarios
  during Testing at the candidate revision. Record actual results
  and untested areas.

## Change summary

- Forward the existing parameter dictionary through every registered
  command candidate without a per-command permission flag or generic
  parameter rejection.
- SH owns validation and interpretation of this task's parameters;
  other command handlers may ignore their dictionary.
- Do not add a parser, attribute-kind model or second map.
- SH owns parameter resolution, validation, execution and output selection.
- Pass only PolicyLimitsSettings to Shell; keep the shared execution context
  free of policy objects that other handlers do not need.
- Interpreter retains authorization, order, identity and dispatch only.
- Add four policy defaults and optional result selection information.
- Remove the shared timeout member and fixed per-batch SH timeout.
- Preserve UI projection, Executor interfaces and durable execution evidence.
