# Design

## Design intent

Move SH execution parameter definitions, resolution, validation, regex filtering and output abbreviation into Executor. Agent forwards explicit parameters, policy defaults, command text and execution context, and delivers the Executor outcome.

Use one execution timeout for command execution and output processing. Potentially hanging operations must remain inside a supervised, terminable execution boundary.

The design preserves the existing Agent command protocol, policy configuration keys, Executor lifecycle, correlation, cancellation, recovery, standalone CLI behavior, full-record retrieval and explicit restart semantics. It does not add a daemon, a generic worker framework, a second execution lifecycle or an Executor dependency on Agent.

The task specification and the accepted corrections in changes.md are authoritative. This document describes the current design; it does not claim that implementation or verification is complete.

## Structural changes

### Executor parameter ownership

File: src/Mezhs.Console.Executor/ShellParameters.cs

- Add: ShellDefaults // Public Executor-owned default values and configured overrides.
- Add: ShellOptions // Effective timeout, limit, start/end counts and regex text.
- Add: Resolve(attributes, defaults) // Sole implementation of parsing, precedence, preview fitting and validation.
- Add: ValidateDefaults(defaults), Describe(defaults) // Reuse rules for startup validation and model instructions.

Preserve case-sensitive names, invariant numeric parsing, regex length restriction, CultureInvariant matching, existing policy timeout range and explicit SH timeout range. Distinguish missing regex from empty regex. Preserve zero limit; only standalone Executor accepts zero timeout.

File: src/Mezhs.Console.Executor/ExecutorService.cs

- Add: Execute(command, directory, ShellOptions, environment) overload // SH entry point sharing the existing correlated admission, persistence and launch path; preserve the existing standalone Execute signature.
- Mod: Execute(command, directory, timeoutSeconds, environment) // Reuse admission without selection; preserve existing signature.
- Mod: correlated admission // Return existing execution or latest explicit restart before resolving changed defaults for an already admitted command.

Keep invalid new parameter errors sequential. Agent retains whole-batch structure and authorization checks.

File: src/Mezhs.Console.Executor/Execution.cs

- Add: nullable effective selection options // Persist selection definition only; existing TimeoutSeconds is the sole persisted timeout.
- Add: selection disposition, selected output, filtered/abbreviated counts and processing failure information.
- Mod: Result // Remains full captured unselected output for Get.
- Mod: ExitCode // Preserve known shell exit code independently of overall outcome.

Selection disposition distinguishes unchanged, changed, empty, unavailable and historical output. This is result metadata, not another lifecycle. Do not duplicate raw output when unchanged or return raw output as a fallback on selection failure.

File: src/Mezhs.Console.Executor/ExecutorStore.cs

- Mod: schema initialization // Add nullable fields using atomic, idempotent migration serialized against concurrent initializers; reuse shared SQLite/LogSql.
- Mod: Create and Claim // Persist/load effective options while retaining atomic claim and correlation uniqueness.
- Add: RecordRawEvidence // Checkpoint captured stdout/stderr and known exit code before potentially failing formatting, without terminal transition. Persist formatted Result before selection when available.
- Mod: Finish // Atomically persist overall status, selected output, counts and errors; preserve checkpoint on exception paths.
- Mod: HeartbeatAndGet // Read supervision state without repeatedly loading large output.
- Add: lightweight status and terminal delivery queries // Poll without loading output; return only selected output or unchanged raw output for Agent delivery.
- Mod: PrepareRestart // Clone existing TimeoutSeconds, effective selection options and context, not prior results. Respect durable unconfirmed-termination evidence.
- Mod: Read // Preserve historical raw records with absent selection metadata.

Resolve completion, cancellation and restart races transactionally. A historical outcome without selection metadata returns its stored raw evidence with a legacy-selection notice, without reprocessing or replay. Explicit Restart alone intentionally reruns the shell.

### Runtime supervision

File: src/Mezhs.Console.Executor/ExecutorRunner.cs

- Mod: Run and RunOwnedProcess // Keep detached Run as sole durable owner; start one monotonic execution deadline at claim, before preparation. Reuse one narrow Executor-local supervision loop across preparation, shell, draining and processing; phases do not independently implement heartbeat, cancellation or deadlines.
- Mod: preparation and I/O // Keep owner responsive through cancellable asynchronous preparation and stdin writes. Never launch a shell from an abandoned preparation operation.
- Mod: output capture // Continue heartbeat and kill observation during bounded draining. Preserve bounded grace for inherited descendant handles.
- Mod: Terminate // Remove unconditional waits; bound termination confirmation, persist explicit unconfirmed-termination evidence, and block both pending handoff and subsequent restart admission when termination cannot be confirmed.
- Add: supervised output processing // Execute potentially unbounded selection in a short-lived child of the same Executor executable.
- Mod: finalization // Record raw evidence before selection and preserve known exit code on all subsequent failures.

Use remaining time from one deadline for all execution work. Check deadline before each phase and before publishing success. Timeout zero in standalone mode means no deadline. Cleanup after expiry is bounded and does not grant additional processing time. Bound database operations using remaining deadline and bounded cleanup allowances; keep SQLite contention off the process supervision path. A delayed or failed write must not permit late successful completion or abandoned active work. Report evidence limitations if storage is unavailable.

Normal direct shell exit may intentionally leave detached descendants. Do not wait indefinitely for inherited handles or kill descendants merely because the direct shell completed. On timeout or cancellation terminate the active owned tree or processing child. Preserve known shell exit code; processing failure does not mean the shell did not run.

File: src/Mezhs.Console.Executor/ExecutorPlatform.cs

- Mod: PrepareShell // Make preparation interruptible while preserving Windows cmd script and Unix shell semantics.
- Mod: temporary file handling // Clean up owned files, including abandoned preparations.

File: src/Mezhs.Console.Executor/ExecutorRuntimeLauncher.cs

- Add: internal processing child launch // Reuse executable resolution for dotnet and apphost; use private redirected streams. Preserve detached Run launch semantics.

File: src/Mezhs.Console.Executor/ExecutorOutputSelection.cs

- Add: Select(rawOutput, effectiveOptions) // Preserve regex-before-abbreviation semantics, newline handling and selection counts.
- Add: internal processing protocol // Transfer input and options; return selection outcome and metadata. No shell execution, durable identity or independent lifecycle.

Preserve .NET regex semantics, including lookaround and backtracking. Remove fixed regex time budgets. The supervising owner terminates the child at the original deadline or cancellation. Use asynchronous pipe transfers so blocked readers and writers cannot suspend supervision. Treat worker crash, invalid response or processing error as execution failure. Skip the selection child when selection is disabled or output is empty. Do not duplicate unchanged output.

Potentially unbounded output formatting must also be supervised. Persist captured streams before formatting, without requiring the formatting operation to succeed. Preserve normal formatted Result and Get representation when available; on formatting failure Get exposes the separately retained captured streams, known exit code and explicit completeness limitations. Agent receives actionable failure and retrieval guidance, not an automatic raw-output fallback. Avoid redundant durable copies where the normal Result already preserves the captured evidence. Keep the processing mechanism narrow, not a generic worker framework.

File: src/Mezhs.Console.Executor/Program.cs

- Mod: entry point // Dispatch a private processing mode before ordinary console dispatch. Preserve public CLI signatures. Worker does not claim an execution, open the lifecycle store or start a shell.

### Agent adapter

File: src/Mezhs.Agent.Api/Commands/Shell.cs

- Mod: ExecuteAsync // Forward normalized attributes, configured defaults, command and context; wait and map durable outcome.
- Rem: Resolve, ParseNumber, SelectOutput and Agent-owned ValidateDefaults.
- Rem: regex time budgets and fallback warnings.

File: src/Mezhs.Agent.Api/Policy/PolicyModels.cs

- Mod: PolicyLimitsSettings // Retain configuration keys and typed configuration behavior; bind Executor-owned default values and range rules.

File: src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs

- Mod: startup validation and model instructions // Delegate to Executor-owned validation and descriptions.

File: src/Mezhs.Agent.Api/Commands/Interpreter.cs

- Mod: Result // Carry selection counts and explicit raw-record retrieval indication. Remove obsolete fallback warning when unused.
- Preserve: whole-batch structure and authorization checks, sequential execution, interruption handling and command correlation.

File: src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs

- Mod: BuildCommandResults // Deliver selected output, overall success, known exit code, actionable error, selection counts and retrieval guidance when filtered, abbreviated or processing failed.
- Preserve: Get invocation with limit zero and empty regex.

File: src/Mezhs.Agent.Api/Policy/PolicyEvaluationService.cs

- Preserve: overall Executor status as source of successful-command evidence. Add regression coverage for exit code zero with Failed or TimedOut status. No policy exceptions.

File: src/Mezhs.Agent.Api/Services/AgentWorker.cs and AgentRecoveryState.cs

- Preserve: existing recovery and cancellation orchestration. Recover stored outcomes through correlation; verify cancellation reaches active output processing.

## Contracts and invariants

### Ownership and boundaries

- Executor owns SH parameter definitions, parsing, defaults, precedence, validation, execution, output selection, persistence and recovery-compatible results.
- Agent owns markup parsing, normalized attribute transport, authorization, command ordering, interruption handling and presentation of the returned outcome.
- Agent forwards the normalized parameter dictionary. The generic command layer does not decide which handlers may accept parameters. SH-specific validation remains in ShellParameters and Executor.
- Executor must not depend on Agent. Policy configuration retains its existing public keys and typed configuration behavior while using Executor-owned defaults and validation.
- The detached Executor Run is the sole durable lifecycle owner. The processing child is an internal operation; it does not claim an execution, own durable identity or create a second lifecycle.

### Parameter and selection semantics

- Preserve case-sensitive parameter names, invariant numeric parsing, regex length restriction, CultureInvariant matching and the existing policy and SH timeout ranges.
- Distinguish an absent regex from an explicitly empty regex.
- Preserve zero output limit. A zero timeout means no deadline only for standalone Executor; SH timeout remains positive.
- Preserve regex-before-abbreviation behavior, preview fitting, newline handling, line counts and valid .NET regex semantics, including lookaround and backtracking.
- Validate a new SH request before launching its shell. Preserve sequential parameter-error behavior; whole-batch structural and authorization checks remain in Agent before sequential execution.
- Preserve existing configured defaults and explicit override precedence.

### Identity, lifecycle and outcome

- Preserve execution correlation and atomic admission. For an already admitted command, return its existing execution or latest explicit restart before resolving changed defaults.
- Persist the effective selection definition with the execution. Existing TimeoutSeconds remains the only persisted timeout.
- Keep one overall execution outcome. Do not add a separate selection lifecycle or a policy exception for successful shell exit followed by failed processing.
- Completed requires shell exit code zero, successful required processing, no cancellation and completion within the deadline.
- A nonzero shell exit yields Failed even if selection succeeds. Processing failure yields Failed or TimedOut even when the shell exit code is zero.
- Confirmed cancellation yields Killed. Unconfirmed termination yields Failed and blocks pending handoff and new restart admission.
- Preserve known shell exit code independently from overall status. If shell and processing both fail, retain both facts.
- Preserve the existing explicit restart contract for historical Dead records. Dead alone is not proof that the process tree terminated. Newly recorded unconfirmed termination must prevent restart admission as well as pending handoff.
- Explicit Restart alone intentionally reruns the shell. Recovery of a stored outcome must not repeat the shell or completed processing.

### Evidence and retrieval

- Execution.Result remains full captured, unselected output for Get. Selection output and its disposition/count metadata are separate delivery data.
- Persist captured stdout/stderr and known exit code before potentially failing formatting or selection. Do not require formatting or selection to succeed before raw evidence is checkpointed.
- Agent receives selected output when selection changed it, or unchanged raw output when no selection is needed. It receives actionable failure and retrieval guidance when selection or formatting fails; it must not silently fall back to raw output.
- Get remains full-record raw retrieval and does not replay the command.
- Historical records without selection metadata remain readable. Return their stored raw evidence with a legacy-selection notice; do not reprocess them.
- Do not duplicate raw output when the selected output is unchanged or when the existing Result already preserves the captured evidence.
- Evidence completeness is limited by what was captured and successfully persisted. Do not promise bytes that were never captured or evidence that storage failure prevented from persisting.

### Persistence and concurrency

- Schema inspection and migration must occur in the same SQLite write transaction using the existing shared foundation. LogSql.Migrate currently reads the version before its transaction; do not reuse that behavior without correction.
- Concurrent initialization must be atomic and idempotent.
- Preserve atomic claim and correlation uniqueness. Resolve completion, cancellation and restart races transactionally.
- Runtime storage operations must have explicit bounded waits. Keep heartbeat and deadline supervision active while writes are pending; test lock contention.
- Lightweight status polling must not repeatedly materialize large output. Terminal delivery must not load both raw and selected output unnecessarily.
- Preserve public Execute, Get, Wait and List signatures and raw retrieval semantics.

## Logical flow

### Admission

    Agent parser and authorization
        -> sequential SH adapter
        -> Executor correlated lookup
           existing: return existing ID or latest explicit restart
           new: resolve and validate attributes against defaults
                persist effective options and context
                launch detached Run owner
        -> wait for durable overall outcome

### Runtime owner

    Claim row atomically
    Start one monotonic deadline
    Prepare and start shell under supervision
    While active: heartbeat, observe cancellation, enforce deadline
    Capture available output and known exit code
    Persist raw evidence without terminal transition
    If necessary: supervise processing child using remaining time
    Finalize overall outcome and metadata atomically
    If restart requested: hand off after termination confirmation

### Output delivery and recovery

    Executor.Get(id) -> full raw durable record
    Agent result -> stored selected output or unchanged raw reference
    Selection failure -> error, known exit code and retrieval guidance
    Historical record -> stored raw evidence and legacy notice
    Explicit restart -> new row, cloned definition, fresh deadline

The processing child performs only output formatting and selection. It receives the captured input and effective options through private redirected streams and returns the selection result and metadata. The parent remains responsible for supervision, persistence, deadline, cancellation and final outcome.

## Failure, concurrency and resource behavior

### Deadline and cancellation

- Start one monotonic execution deadline when the execution is claimed, before preparation.
- Use the remaining time from this deadline for preparation, shell execution, output draining, processing and execution-related persistence. Check the deadline before each phase and before publishing success.
- Timeout zero in standalone mode means no deadline. SH timeout remains positive.
- Cancellation and timeout must be observed during preparation, shell execution, output draining and processing.
- Make preparation and stdin writes cancellable and asynchronous. Never launch a shell from an abandoned preparation operation.
- Continue heartbeat and cancellation observation during bounded output draining. Preserve bounded grace for inherited descendant handles.
- Do not wait indefinitely for process termination. Bound termination confirmation and persist explicit unconfirmed-termination evidence.
- On timeout or cancellation, terminate the active owned process tree or processing child. A normal direct shell exit may intentionally leave detached descendants; do not kill them merely because the direct shell completed.
- Do not allow pending handoff or a new restart when newly recorded termination evidence is unconfirmed. Preserve historical explicit restart behavior for Dead records.
- Cleanup after expiry is bounded and does not grant additional processing time.

### Processing isolation

- Run potentially unbounded regex selection and output formatting in a short-lived child of the same Executor executable.
- Preserve .NET regex semantics; do not add fixed regex time budgets.
- Use asynchronous pipe transfers. Blocked readers or writers must not suspend parent supervision.
- The parent terminates the processing child at the original deadline or on cancellation.
- Treat worker crash, invalid response and processing error as execution failure.
- Skip the child when selection is disabled or output is empty.
- Prevent the processing child from surviving owner loss indefinitely through a private parent-liveness mechanism or appropriate platform containment. Do not add a global watchdog.
- Reuse executable resolution for dotnet and apphost. The child uses private redirected streams and does not open the lifecycle store or start a shell.

### Storage, contention and evidence

- Use atomic, idempotent migration and transactional race handling as described above.
- Bound database operations using the remaining deadline and bounded cleanup allowances. SQLite contention must not block process supervision or suppress heartbeat and cancellation.
- A delayed or failed write must not permit late successful completion or abandoned active work.
- Checkpoint captured stdout/stderr and known exit code before potentially failing formatting. Preserve the checkpoint on exception paths.
- If storage is unavailable, report the evidence and persistence limitations. Do not claim that captured output is durable when the write failed.
- Bound temporary-file cleanup, termination confirmation and other cleanup work. Cleanup must not extend the execution deadline.

### Resource limits and known bounds

- Preserve the existing regex length restriction, configured output limit, preview-fitting behavior and timeout ranges. Do not silently change these limits as part of this ownership change.
- Use lightweight status polling so supervision does not repeatedly load large output records.
- Avoid redundant raw-output copies. Persist selection metadata and selected output only as required for delivery and recovery.
- Use a short-lived processing child, not a persistent worker pool or generic job framework.
- This design does not introduce new numeric memory, disk, queue or concurrency limits. Do not claim such limits unless an existing setting or an implemented mechanism enforces them. Record any newly discovered unbounded resource path as a risk rather than implying the execution timeout alone bounds memory or disk use.

## Alternatives and complexity

- **Agent-side selection:** Rejected because it leaves execution-specific validation and potentially unbounded processing in the Agent host, outside the Executor deadline and recovery boundary. Move the single implementation to Executor.
- **A separate ExecuteShell API:** Rejected by the owner. Use a typed ShellOptions overload on the existing Execute admission path so standalone execution and SH share correlation, admission, persistence and launch behavior without a second admission surface.
- **In-process regex processing with a fixed timeout:** Rejected because fixed regex budgets change valid .NET regex behavior and cannot reliably interrupt all processing. A short-lived child preserves regex semantics while allowing the parent to enforce the original deadline.
- **A generic worker framework, daemon or second lifecycle:** Rejected because only output processing requires a separate termination boundary. Reuse the existing detached Run owner and add a narrow private processing mode.
- **Raw-output fallback after selection failure:** Rejected because it can conceal a processing failure and deliver unexpectedly large or unfiltered output. Return an actionable failure and guidance to use Get instead.
- **Duplicated raw-output storage:** Avoid when the existing Result already preserves captured evidence. Keep selection metadata separate and do not duplicate unchanged output.
- **Repeated selection during recovery:** Rejected. Persist the outcome and recover it through correlation. Historical records without selection metadata return their stored raw evidence with a legacy notice.

## Compatibility and migration

- Preserve SH markup, supported policy configuration keys, typed configuration behavior, authorization, command order and sequential parameter-error behavior.
- Preserve public Executor Execute, Get, Wait and List signatures, standalone CLI signatures, raw Get retrieval, execution correlation and explicit restart semantics.
- Add a typed ShellOptions overload to the existing Execute admission path. Keep the existing timeout-based Execute overload for standalone use.
- Keep existing TimeoutSeconds as the sole persisted timeout. Add nullable effective selection options and nullable selection/result metadata.
- Add schema fields through an atomic, idempotent migration serialized against concurrent initializers in the same SQLite write transaction.
- Preserve historical records with absent selection metadata. They remain readable through Get and return stored raw evidence with a legacy-selection notice; do not replay or reprocess them.
- PrepareRestart clones the existing timeout, effective selection options and context, but not prior results. Preserve the explicit historical Dead restart behavior; newly recorded unconfirmed termination blocks restart admission.
- Preserve existing normal formatted Result and Get representation when available. If formatting fails, Get exposes separately retained captured streams, known exit code and explicit completeness limitations.
- Update ExecutorRuntime.md, ExecutorCli.md, AgentRuntime.md, AgentToolsAndCommandProtocol.md and AgentRecovery.md after implementation. Preserve historical design records and mark superseded decisions.

## Verification plan

- Extend Executor lifecycle and deterministic tests for positive and zero timeout, combined shell and processing deadline, invalid regex before launch, pathological regex termination, processing faults, heartbeat, cancellation and raw evidence. Use synchronization or an isolated deterministic test seam for timing-sensitive tests.
- Verify default and explicit parameter precedence, case-sensitive names, missing versus empty regex, zero output limit, standalone zero timeout and positive SH timeout.
- Verify no replay using observable side effects and repeated correlated admission. Verify effective parameters survive explicit restart. Test historical records and concurrent migration.
- Verify bounded database contention while heartbeat, cancellation and deadline supervision remain active. Test concurrent schema initialization and transactional completion/cancellation/restart races.
- Verify deterministic formatting failure with retained raw streams, lightweight polling during a large-output checkpoint, worker owner-loss containment and blocked restart after unconfirmed termination.
- Extend policy-decoder and agent-protocol-result tests for selection semantics, defaults, overrides, empty output, failure guidance and unchanged raw Get.
- Run agent-executor-evidence, agent-cancel-recovery, executor-self-restart and applicable architecture checks. Verify that exit code zero with Failed or TimedOut status cannot satisfy successful-command policy.
- Run relevant Release builds, scripted provider tests and isolated guest-model Agent integration as specified. Record actual verification and limitations.
- Verify Windows execution and applicable Unix behavior, especially blocked stdin and termination. Do not claim untested platform support.

## Risks and limitations

- Blocking regex, synchronous stdin writes, output draining or termination waits may defeat the unified deadline if the supervising boundary is incomplete.
- Incorrect timeout or cancellation supervision may leave processes running, disrupt heartbeat or break restart handoff.
- Output processing failure may obscure a completed side effect and encourage accidental replay. Preserve known exit code, durable evidence and explicit retrieval guidance.
- Schema migration, concurrent initialization or database contention may affect recovery and evidence persistence. Use the existing shared SQLite foundation and deterministic contention tests.
- Raw evidence cannot include bytes that were not captured, and storage failure can prevent captured evidence from becoming durable. Report these limitations explicitly.
- A process deadline bounds execution work, not physical OS cleanup or storage latency. Cleanup must be bounded and cannot grant further processing time.
- Ordinary local OS process creation is assumed responsive. Isolate blocking operations if verification disproves this assumption.
- Numeric memory, disk and concurrency limits are not newly defined by this design. Do not claim they are bounded without an enforcing mechanism.
- Verify Windows and Unix process, pipe and termination behavior independently. Do not claim platform support that was not exercised.
- Explicit owner approval of this design is mandatory before application implementation. No merge or release authorization is implied.

## Change summary

- Affected files: Executor parameter contract, service, runner, platform, launcher, store, execution model and private worker entry point; Agent SH adapter, policy settings/decoder, result delivery and relevant tests.
- Added elements: Executor-owned SH definitions, durable effective options and selection metadata, raw evidence checkpoint, supervised processing mode.
- Modified elements: deadline, process supervision, terminal persistence, restart cloning, recovery mapping, protocol guidance and startup validation.
- Removed elements: Agent-side parameter resolution, filtering, abbreviation, independent regex budgets and original-output fallback.
- Preserved contracts: SH markup, supported policy keys, authorization and ordering, public CLI signatures, raw Get retrieval, correlation identity and explicit restart semantics.
