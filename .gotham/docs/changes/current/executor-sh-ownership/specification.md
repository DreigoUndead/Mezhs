# Executor SH ownership

## What

Move SH execution parameter definitions, resolution, validation, regex filtering and output abbreviation into Executor. Agent forwards explicit parameters, policy defaults, command text and execution context, and delivers the Executor outcome.

Use one execution timeout covering command execution and output processing. Potentially hanging operations must be supervised and terminable.

## Why

Currently Agent performs output selection inside its own host process, after Executor has completed the shell execution. Regex processing has independent time budgets and fallback behavior. Recovery can repeat selection. This splits execution ownership and leaves processing outside the execution timeout.

## Where

- Agent command interpreter and Shell: preserve markup parsing, authorization, ordering and context forwarding; remove execution-specific parameter processing.
- Agent policy configuration: supply configured defaults and retain startup validation through Executor-owned rules.
- Executor service, runner and store: own parameter interpretation, validation, execution supervision, output selection, durable evidence and recovery-compatible results.
- Executor CLI: preserve standalone operation and full-record retrieval.
- Agent result delivery: present Executor outcome, selection metadata and actionable retrieval guidance.

## Documentation

- [Agent runtime](../../../architecture/AgentRuntime.md)
- [Agent command protocol](../../../architecture/AgentToolsAndCommandProtocol.md)
- [Executor runtime](../../../architecture/ExecutorRuntime.md)
- [Executor CLI](../../../architecture/ExecutorCli.md)
- [Agent recovery](../../../architecture/AgentRecovery.md)
- [Architecture principles](../../../architecture/ArchitecturePrinciples.md)
- [Security boundaries](../../../architecture/SecurityBoundaries.md)
- [Testing](../../../routine/Testing.md)
- [Isolated instance](../../../routine/IsolatedInstance.md)
- [Previous SH parameters specification](../sh-command-parameters/specification.md)

## Requirements

- Preserve SH syntax, normalized explicit parameters, case sensitivity, policy defaults and override precedence, including empty regex and zero output limit.
- Executor owns parameter definitions and validation. Avoid duplicate definitions, validation and processing in Agent. Retain the Agent policy configuration contract.
- Reject invalid parameters and invalid regex before launching the affected shell. Preserve existing sequential parameter-error behavior and whole-batch structural and authorization checks.
- Preserve regex-before-abbreviation behavior, preview fitting, line counts and existing valid regex semantics.
- Apply a single execution deadline covering command execution and output processing. Remove independent regex time budgets and original-output fallback logic.
- Keep potentially hanging operations inside a supervised, terminable execution boundary. Preserve heartbeat, cancellation and restart handoff.
- Executor has one overall execution outcome. Output processing failure is execution failure, including when the shell exited successfully. Do not introduce separate command-success policy exceptions or parallel lifecycle state machines.
- Distinguish command execution failure from output processing failure through actionable errors. Preserve known exit code and available raw execution evidence. Do not imply that a processing failure means the shell never ran.
- Preserve complete captured raw records independently of output selection. Keep full-record Get retrieval available without replaying the original command. Provide retrieval guidance after selection failure as well as truncation.
- Preserve durable identity, correlation, cancellation, recovery and explicit restart behavior. Recover existing execution outcomes without repeating the shell or its completed processing. Keep historical records readable.
- Preserve standalone Executor behavior, including existing CLI signatures and explicit zero timeout semantics. SH timeout remains positive.
- Prefer minimal implementation and existing architectural boundaries. Executor must not depend on Agent. Do not add a daemon, generic framework or unnecessary abstractions.
- Remove obsolete implementation, configuration if genuinely unused, tests and documentation; retain existing supported policy configuration keys and relevant regression coverage.
- Update architecture and runtime guidance. Obtain explicit owner approval of the technical design before application implementation.

## Risks

- Blocking regex, synchronous stdin writes, output draining or termination waits may defeat the unified deadline.
- Incorrect timeout or cancellation supervision may leave processes running, disrupt heartbeat or break restart handoff.
- Output processing failure may obscure a completed side effect and encourage accidental replay.
- Persisting selected output or effective parameters may introduce migration and recovery incompatibilities.
- Incorrect status handling may change policy completion evidence or standalone Executor behavior.
- Raw evidence may be lost if processing fails before persistence.
- Prior SH design assigned selection to Agent; this task intentionally supersedes that ownership decision.

## Acceptance criteria

- Plain SH and every supported parameter retain their documented valid behavior, except the intentionally removed regex fallback and separate time budgets.
- Executor rejects invalid requests before shell launch; Agent remains a thin adapter. No duplicate execution-parameter rules or Agent-side output selection remain.
- Deterministic regression tests verify combined timeout, pathological regex termination, invalid regex rejection, output-processing errors, preservation of exit code and available raw evidence, and no automatic replay.
- Existing selection semantics, policy defaults, explicit overrides, raw Get retrieval, cancellation, recovery, correlation, standalone execution and restart handoff are verified.
- A processing failure yields one failed or timed-out execution outcome and does not satisfy successful-command policy requirements.
- Existing execution records remain readable after migration; newly recorded outcomes are recoverable without repeating completed processing.
- Relevant Release build, Executor lifecycle and self-restart tests, policy tests, Agent evidence and cancellation/recovery tests, and isolated Agent integration checks pass. Record actual verification and limitations.
- Owner waived authenticated profile provisioning provided another model can be used for testing. Use an isolated guest model for live verification and scripted provider responses for deterministic tests; report unavailable checks explicitly.
- Owner explicitly approves the design before application implementation. No merge or release without applicable approval.
