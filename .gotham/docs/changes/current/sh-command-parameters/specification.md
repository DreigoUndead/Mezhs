# SH command parameters

## What

Add optional parameters to SH commands: `timeout`, `limit`,
`limitStart`, `limitEnd` and `regex`.

An Agent can change the execution timeout and select the output that it
receives for each command. A command without parameters remains valid.

## Why

Long commands need different timeouts. Large command results can consume
the model context. The Agent needs to select relevant output without
loss of execution evidence.

## Where

- Agent command protocol: carry the existing normalized parameter dictionary through the generic command path. Command-specific handlers own parameter interpretation.
- Agent policy and configuration: supply default values and preserve
  command authorization.
- Executor: execute the shell and retain durable execution evidence.
- Agent result delivery and recovery: return selected output and permit
  retrieval of the complete recorded result.
- Agent instructions: describe the parameters and their effects.

The Design role must establish technical changes against current main.
Do not reuse the old branch design, code, tests or implementation evidence.

## Documentation

- [Agent command protocol](../../../architecture/AgentToolsAndCommandProtocol.md)
- [Agent runtime](../../../architecture/AgentRuntime.md)
- [Executor runtime](../../../architecture/ExecutorRuntime.md)
- [Executor CLI](../../../architecture/ExecutorCli.md)
- [Agent recovery](../../../architecture/AgentRecovery.md)
- [Security boundaries](../../../architecture/SecurityBoundaries.md)
- [Rich UI](../../../architecture/SupportedRichUi.md)
- [Build](../../../routine/Build.md)
- [Testing](../../../routine/Testing.md)
- [Isolated instance](../../../routine/IsolatedInstance.md)
- [Credentials](../../../routine/Credentials.md)

Functional reference: [old plan](https://github.com/DreigoUndead/Mezhs/blob/feature/sh-command-parameters/specifications/planned/sh-command-parameters/plan.md).
Use the functional requirements only.

## Requirements

- Accept the following optional SH parameters.

  | Parameter | Default if not configured | Effect |
  | --- | --- | --- |
  | timeout | 60 | Positive execution timeout in seconds |
  | limit | 0 | Maximum output line count before abbreviation; zero disables line abbreviation |
  | limitStart | 10 | Number of initial lines in abbreviated output |
  | limitEnd | 10 | Number of final lines in abbreviated output |
  | regex | None | Filter output lines before line abbreviation |

- Carry the existing normalized parameter dictionary for every registered command candidate. Do not add a per-command permission flag or reject parameters at the generic registry boundary. SH handles the parameter names defined here; other handlers may ignore or independently interpret their parameters.
- Use the explicit command value before the policy default. Use the
  built-in default when neither value is present.
- Preserve the existing configured command timeout as the policy default.
  An explicit positive timeout can override that default.
- Allow policy defaults for the output parameters. An explicitly empty
  regex disables an inherited filter.
- Apply the regex to output lines before the line limit. Bound regex
  evaluation.
- When the selected line count exceeds a nonzero limit, return the
  specified initial and final lines without overlap. Identify the
  omitted line count. Zero preview counts are valid. Fit implicit
  preview defaults within a smaller limit. Reject incompatible
  explicitly supplied preview counts.
- SH must reject unsupported SH parameter names or invalid values without launching the affected shell. Report the command error to the Agent.
  Do not undo or replay earlier completed commands.
- Preserve the current whole-batch structural and policy validation,
  command placement rules (including direct children of a root escape),
  opaque command bodies, command order and completion rules.
- Keep the complete durable execution output, error, status and exit
  code independent of output selection.
- When output is abbreviated, provide a usable way to retrieve the
  full existing record through the Executor Get command, without
  rerunning the original command. Retrieval must not inherit line
  filtering or abbreviation from policy defaults.
- Preserve the existing separate model-prompt character safeguard and
  identify truncation when it applies. Do not promise that retrieval
  bypasses that safeguard.
- Preserve current policy configuration, message templates, Executor
  CLI compatibility and recovery guarantees. Do not restore unrelated
  changes from the old branch.
- Update the affected protocol instructions and documentation.

## Risks

- Parameter parsing can change the command containment or authorization
  boundary.
- Invalid parameter handling can change batch behavior or cause an
  earlier command to run again.
- Incorrect recovery can repeat a host action or return inconsistent
  output after a restart.
- Regex evaluation can consume excessive resources.
- Output selection can hide failure evidence or make full output
  unavailable.
- A timeout override changes execution duration. It must not grant
  additional command permissions.

## Acceptance criteria

- A plain SH command retains the current behavior.
- Each parameter works alone and in combination. Explicit values take
  precedence over policy defaults; omitted values use the documented
  defaults.
- The configured timeout and both shorter and longer explicit timeouts
  are enforced as specified.
- Regex filtering, empty regex override, zero and small limits, exact
  thresholds, zero previews, omitted counts and nonoverlapping previews
  produce the documented output.
- Invalid numeric values, unknown SH parameter names, invalid regex and
  incompatible explicit preview sizes report errors without starting
  the affected shell. Regex evaluation is bounded.
- The generic command path forwards parameter dictionaries without
  per-command permission flags or generic rejection. Non-SH command
  behavior remains unchanged.
- Malformed command syntax and denied commands preserve the current
  fail-closed behavior. Inert nested commands remain inert. Command
  ordering and completion semantics remain unchanged.
- Complete execution history and exit/status/error evidence remain
  available. Retrieval obtains the recorded result without executing
  the original command again.
- Cancellation and recovery do not replay already launched commands.
- The model receives accurate parameter and result guidance, including
  the independent prompt truncation notice.
- Relevant build, automated regression tests and isolated live tests
  verify the changed and affected existing behavior at the candidate
  revision. Record actual results and untested areas.
