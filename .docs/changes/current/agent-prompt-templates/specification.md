# Agent prompt templates

## What

Move all fixed model-facing message text in AgentPromptBuilder to agent.yaml. Keep instructions.yaml as the source for reusable policy instructions. The builder selects templates and inserts runtime values. The policy engine continues to enforce policy.

## Why

Agent prompt wording must be configurable without a C# build. Hardcoded completion guidance currently bypasses the policy message configuration.

## Where

- src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs: initial prompt, bootstrap, continuation, correction, and command result composition.
- agent.yaml: global messages and policy-specific message overrides.
- src/Mezhs.Agent.Api/Configuration/AgentOptions.cs: message settings.
- src/Mezhs.Agent.Api/Policy/: message merge, compilation, and completion enforcement.
- tests/policy-decoder.ps1 and Agent API tests: prompt and policy verification.
- .docs/specifications/current/agent-runtime.md: current message configuration contract.

## Requirements

- Move the fixed initial prompt framing, policy instructions heading, missing-error message, truncation notice, and completion guidance into the YAML message configuration.
- Reuse the existing message configuration and policy override mechanism. Prefer deletion and reuse over a new abstraction.
- Keep execution identifiers, raw task, host OS/shell, timeout, command data, result truncation limit, origin identifiers, and enforcement logic in code.
- Preserve the exact task text and treat command results as opaque data. Preserve command-result trust guidance.
- Keep RequireDone and required command evidence as runtime enforcement rules. Keep the distinction between completion of an execution and success of its task. An owner-input blocker must be reportable before DONE.
- Preserve guidance for custom RequireDone policies, or obtain explicit owner approval for a documented configuration migration. Do not silently weaken completion behavior.
- Preserve the effective policy snapshot contract. Determine compatibility with existing explicit config files and recovered executions before implementation.
- No changes to command grammar, shell permissions, integration behavior, or unrelated prompt producers without owner approval.

## Risks

- Moving completion guidance only into the development policy can remove guidance for other RequireDone policies.
- Adding required message fields can invalidate explicit configurations or older snapshots. Establish actual loading and recovery behavior during Design.
- Substitution order can alter raw task text or opaque result JSON.
- PolicyDecoder also generates model instructions, including command protocol prose. It is a separate producer, outside the requested builder scope. Report it for owner consideration; do not silently expand scope.

## Acceptance criteria

- AgentPromptBuilder contains no fixed human-readable agent message prose; runtime metadata and template keys can remain.
- The effective YAML policy controls initial, continuation, correction, and command-result wording.
- Generic and DONE-required executions receive appropriate instructions. Runtime enforcement is unchanged.
- Configured message overrides, literal placeholder-like input, truncation, error fallback, and snapshot/config compatibility are tested.
- Relevant build, automated tests, live Agent verification, and independent review pass, or blockers are escalated per Gotham.
- Documentation describes the final template contract.
