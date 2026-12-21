# Design

## Structural changes

### Executor parameter ownership

File: src/Mezhs.Console.Executor/ShellParameters.cs

Add: ShellDefaults // Public Executor-owned default values and configured overrides.
Add: ShellOptions // Effective timeout, limit, start/end counts and regex text.
Add: Resolve(attributes, defaults) // Sole implementation of parsing, precedence, preview fitting and validation.
Add: ValidateDefaults(defaults), Describe(defaults) // Reuse rules for startup validation and model instructions.

Preserve case-sensitive names, invariant numeric parsing, regex length restriction, CultureInvariant matching, existing policy timeout range and explicit SH timeout range. Distinguish missing regex from empty regex. Preserve zero limit; only standalone Executor accepts zero timeout.

File: src/Mezhs.Console.Executor/ExecutorService.cs

Add: ExecuteShell(command, directory, attributes, defaults, environment) // Resolve and validate new SH requests before launch.
Mod: Execute(command, directory, timeoutSeconds, environment) // Reuse admission without selection; preserve existing signature.
Mod: correlated admission // Return existing execution or latest explicit restart before resolving changed defaults for an already admitted command.

Keep invalid new parameter errors sequential. Agent retains whole-batch structure and authorization checks.

File: src/Mezhs.Console.Executor/Execution.cs

Add: nullable effective selection options // Persist execution definition.
Add: selection disposition, selected output, filtered/abbreviated counts and processing failure information.
Mod: Result // Remains full captured unselected output for Get.
Mod: ExitCode // Preserve known shell exit code independently of overall outcome.

Selection disposition distinguishes unchanged, changed, empty, unavailable and historical output. This is result metadata, not another lifecycle. Do not duplicate raw output when unchanged or return raw output as a fallback on selection failure.

File: src/Mezhs.Console.Executor/ExecutorStore.cs

Mod: schema initialization // Add nullable fields using atomic, idempotent migration serialized against concurrent initializers; reuse shared SQLite/LogSql.
Mod: Create and Claim // Persist/load effective options while retaining atomic claim and correlation uniqueness.
Add: RecordRawEvidence(id, exitCode, result) // Checkpoint evidence before selection without terminal transition.
Mod: Finish // Atomically persist overall status, selected output, counts and errors; preserve checkpoint on exception paths.
Mod: HeartbeatAndGet // Read supervision state without repeatedly loading large output.
Mod: PrepareRestart // Clone effective options and context, not prior results.
Mod: Read // Preserve historical raw records with absent selection metadata.

Resolve completion, cancellation and restart races transactionally. A historical outcome without selection metadata returns its stored raw evidence with a legacy-selection notice, without reprocessing or replay. Explicit Restart alone intentionally reruns the shell.

### Runtime supervision

File: src/Mezhs.Console.Executor/ExecutorRunner.cs

Mod: Run and RunOwnedProcess // Keep detached Run as sole durable owner; start one monotonic execution deadline at claim, before preparation.
Mod: preparation and I/O // Keep owner responsive through cancellable asynchronous preparation and stdin writes. Never launch a shell from an abandoned preparation operation.
Mod: output capture // Continue heartbeat and kill observation during bounded draining. Preserve bounded grace for inherited descendant handles.
Mod: Terminate // Remove unconditional waits; bound termination confirmation and block restart handoff when termination cannot be confirmed.
Add: supervised output processing // Execute potentially unbounded selection in a short-lived child of the same Executor executable.
Mod: finalization // Record raw evidence before selection and preserve known exit code on all subsequent failures.

Use remaining time from one deadline for all execution work. Check deadline before each phase and before publishing success. Timeout zero in standalone mode means no deadline. Cleanup after expiry is bounded and does not grant additional processing time. Bound database operations; report evidence limitations if storage is unavailable.

Normal direct shell exit may intentionally leave detached descendants. Do not wait indefinitely for inherited handles or kill descendants merely because the direct shell completed. On timeout or cancellation terminate the active owned tree or processing child. Preserve known shell exit code; processing failure does not mean the shell did not run.

File: src/Mezhs.Console.Executor/ExecutorPlatform.cs

Mod: PrepareShell // Make preparation interruptible while preserving Windows cmd script and Unix shell semantics.
Mod: temporary file handling // Clean up owned files, including abandoned preparations.

File: src/Mezhs.Console.Executor/ExecutorRuntimeLauncher.cs

Add: internal processing child launch // Reuse executable resolution for dotnet and apphost; use private redirected streams. Preserve detached Run launch semantics.

File: src/Mezhs.Console.Executor/ExecutorOutputSelection.cs

Add: Select(rawOutput, effectiveOptions) // Preserve regex-before-abbreviation semantics, newline handling and selection counts.
Add: internal processing protocol // Transfer input and options; return selection outcome and metadata. No shell execution, durable identity or independent lifecycle.

Preserve .NET regex semantics, including lookaround and backtracking. Remove fixed regex time budgets. The supervising owner terminates the child at the original deadline or cancellation. Use asynchronous pipe transfers so blocked readers and writers cannot suspend supervision. Treat worker crash, invalid response or processing error as execution failure. Skip the selection child when selection is disabled or output is empty. Do not duplicate unchanged output.

Potentially unbounded output formatting must also be supervised. Preserve available captured evidence before selection; if capture or formatting fails, record available evidence and the reason it is incomplete. Keep the processing mechanism narrow, not a generic worker framework.

File: src/Mezhs.Console.Executor/Program.cs

Mod: entry point // Dispatch a private processing mode before ordinary console dispatch. Preserve public CLI signatures. Worker does not claim an execution, open the lifecycle store or start a shell.

### Agent adapter

File: src/Mezhs.Agent.Api/Commands/Shell.cs

Mod: ExecuteAsync // Forward normalized attributes, configured defaults, command and context; wait and map durable outcome.
Rem: Resolve, ParseNumber, SelectOutput and Agent-owned ValidateDefaults.
Rem: regex time budgets and fallback warnings.

File: src/Mezhs.Agent.Api/Policy/PolicyModels.cs

Mod: PolicyLimitsSettings // Retain configuration keys and typed configuration behavior; bind Executor-owned default values and range rules.

File: src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs

Mod: startup validation and model instructions // Delegate to Executor-owned validation and descriptions.

File: src/Mezhs.Agent.Api/Commands/Interpreter.cs

Mod: Result // Carry selection counts and explicit raw-record retrieval indication. Remove obsolete fallback warning when unused.
Preserve: whole-batch structure and authorization checks, sequential execution, interruption handling and command correlation.

File: src/Mezhs.Agent.Api/Services/AgentPromptBuilder.cs

Mod: BuildCommandResults // Deliver selected output, overall success, known exit code, actionable error, selection counts and retrieval guidance when filtered, abbreviated or processing failed.
Preserve: Get invocation with limit zero and empty regex.

File: src/Mezhs.Agent.Api/Policy/PolicyEvaluationService.cs

Preserve: overall Executor status as source of successful-command evidence. Add regression coverage for exit code zero with Failed or TimedOut status. No policy exceptions.

File: src/Mezhs.Agent.Api/Services/AgentWorker.cs and AgentRecoveryState.cs

Preserve: existing recovery and cancellation orchestration. Recover stored outcomes through correlation; verify cancellation reaches active output processing.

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

Completed requires shell exit code zero, successful required processing, no cancellation and completion within deadline. Nonzero shell exit yields Failed even if selection succeeds. Processing failure yields Failed or TimedOut even with exit code zero. Confirmed cancellation yields Killed; unconfirmed termination yields Failed and blocks restart handoff. Preserve known exit code and available raw evidence. If shell and processing both fail, retain both facts. Do not start selection after timeout or cancellation.

### Output recovery

    Executor.Get(id) -> full raw durable record
    Agent result -> stored selected output or unchanged raw reference
    Selection failure -> error, known exit code and retrieval guidance
    Historical record -> stored raw evidence and legacy notice
    Explicit restart -> new row, cloned definition, fresh deadline

## Change summary

- Affected files: Executor parameter contract, service, runner, platform, launcher, store, execution model and private worker entry point; Agent SH adapter, policy settings/decoder, result delivery and relevant tests.
- Added elements: Executor-owned SH definitions, durable effective options and selection metadata, raw evidence checkpoint, supervised processing mode.
- Modified elements: deadline, process supervision, terminal persistence, restart cloning, recovery mapping, protocol guidance and startup validation.
- Removed elements: Agent-side parameter resolution, filtering, abbreviation, independent regex budgets and original-output fallback.
- Unchanged contracts: SH markup, supported policy keys, authorization and ordering, public CLI signatures, raw Get retrieval, correlation identity and explicit restart semantics.

## Verification plan

- Extend Executor lifecycle and deterministic tests for positive and zero timeout, combined shell and processing deadline, invalid regex before launch, pathological regex termination, processing faults, heartbeat, cancellation and raw evidence. Use synchronization or an isolated deterministic test seam for timing-sensitive tests.
- Verify no replay using observable side effects and repeated correlated admission. Verify effective parameters survive explicit restart. Test historical records and concurrent migration.
- Extend policy-decoder and agent-protocol-result tests for selection semantics, defaults, overrides, empty output, failure guidance and unchanged raw Get.
- Run agent-executor-evidence, agent-cancel-recovery, executor-self-restart and applicable architecture checks. Verify that exit code zero with Failed or TimedOut status cannot satisfy successful-command policy.
- Run relevant Release builds, scripted provider tests and isolated guest-model Agent integration as specified. Record actual verification and limitations.
- Verify Windows execution and applicable Unix behavior, especially blocked stdin and termination. Do not claim untested platform support.
- Update ExecutorRuntime.md, ExecutorCli.md, AgentRuntime.md, AgentToolsAndCommandProtocol.md and AgentRecovery.md after implementation. Preserve historical design records and mark superseded decisions.

## Constraints and limitations

- A process deadline bounds execution work, not physical OS cleanup or storage latency. Cleanup must be bounded and cannot grant further processing time. Report termination or persistence failures explicitly.
- Preserve captured raw evidence; do not promise bytes never captured or durability during storage failure.
- Verify that preparation, capture, formatting and finalization cannot defeat supervision. Ordinary local OS process creation is assumed responsive; isolate blocking operations if verification disproves this assumption.
- Explicit owner approval of this design is mandatory before application implementation. No merge or release authorization is implied.
