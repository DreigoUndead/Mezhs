# Executor architecture

Executor makes each host execution independently observable through one durable SQLite row, one runtime owner process and one owned shell/process. It supports detached execution, heartbeat, timeout, kill, restart lineage, self-restart handoff and lazy reconciliation of stale active owners. Agent API and Agent Web project shell state from Executor instead of maintaining a second shell lifecycle copy.

See [Core storage](CoreApiAndPersistence.md), [Agent](AgentRuntime.md) and [Executor commands](ExecutorCli.md).


## Current runtime contracts

Executor owns host process lifetime and durable execution history. Agent validates policy before invocation. See [CLI reference](ExecutorCli.md).

## Original lifecycle requirements

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 12. Execution State Model

Keep the state machine small.

A reasonable initial model is:

```text
Created
Running
KillRequested
Completed
Failed
Killed
TimedOut
Dead
```

Meaning:

#### `Created`

The durable row exists but has not yet been successfully claimed by its runtime owner.

#### `Running`

A `Run` process atomically claimed the row and is responsible for the owned shell/process.

#### `KillRequested`

A caller requested termination. The running owner must observe this and terminate its owned process tree.

#### `Completed`

The owned process exited successfully according to its exit code semantics.

#### `Failed`

Execution infrastructure failed, or the owned process exited unsuccessfully.

The shell exit code must remain available separately.

#### `Killed`

The owner terminated the process because a kill request was observed.

#### `TimedOut`

The owner terminated the process because the configured execution timeout expired.

#### `Dead`

A later observer found stale active state/heartbeat and cannot prove a clean terminal transition.

`Dead` is detection of lost ownership, not proof that every descendant process disappeared.

Do not add extra states unless they encode a real externally meaningful lifecycle distinction.

---

### 14. Kill Semantics

`Kill(id)` should change durable state; it should not depend on direct IPC to the running process.

For an active execution:

```text
Running
   |
   | Kill(id)
   v
KillRequested
   |
   | owner observes status on heartbeat cycle
   v
terminate owned process tree
   |
   v
Killed
```

The execution owner already wakes periodically for heartbeat, so observing requested state changes there keeps the architecture small.

There is no need for:

- named-pipe cancellation;
- HTTP callbacks;
- process discovery by executable name;
- a global supervisor.

If `Kill` is requested while the row is still `Created`, implementation may terminally mark it killed before it ever starts, as long as `Run` cannot subsequently claim it.

If the execution is already terminal, `Kill` should return the existing terminal record rather than inventing a new lifecycle.

---

### 15. Restart Semantics

Restart always means **a new execution**.

Never reset/reuse the old row.

The old execution keeps its original PK and full history.

The new execution receives a new SQLite PK.

Example:

```text
Restart(381)

old execution: 381
new execution: 382
```

The new row clones the execution definition required to run again, including at least:

- command;
- working directory;
- execution timeout;
- relevant stored execution context/environment.

The new row should retain restart lineage, e.g. `RestartedFromId = 381`, if the exact schema remains simple.

`Restart` returns the **new execution ID**.

#### Restart race semantics

A natural completion race should not make restart meaningless.

If execution `381` finishes normally at the same moment somebody requests `Restart(381)`, the restart request still means "run this again" and should create the new execution.

#### Self-restart constraint

Self-restart deserves special care.

The primary use case includes Agent API restarting itself.

A naïve implementation can fail like this:

```text
Agent.Api process
   |
   +-- starts Executor Restart helper

old Executor owner kills Agent.Api process tree
   |
   +-- accidentally kills the Restart helper/replacement as a descendant
```

Therefore restart must not rely on a helper that belongs to the very child process tree being terminated.

The surviving execution owner (`Run` process) is the natural handoff point because it exists outside the owned child shell/process.

A robust implementation may therefore use this pattern:

```text
Restart(oldId)

1. create replacement row/newId transactionally
2. request termination of old execution
3. old execution owner observes the request
4. old owner terminates its child
5. surviving old owner starts independent Run <newId>
6. old owner finalizes old execution and exits
```

If the old execution is already terminal/dead, the `Restart` caller may start `Run <newId>` directly.

The exact implementation may differ, but the invariant is mandatory:

> **Restarting a process must not depend on a process that will be killed as part of the restart.**

This is especially important for Agent API self-restart.

---

### 16. Timeout Semantics

The execution owner enforces the configured execution timeout.

When the timeout expires:

1. terminate the owned process tree;
2. capture whatever output can safely be captured;
3. store timeout error/evidence;
4. transition to `TimedOut`;
5. stop heartbeating and exit.

Timeout is an execution-owner responsibility.

No external watchdog is required.

For ordinary Agent SH work, Agent policy supplies the default timeout; an explicit positive SH timeout overrides it. Executor receives the effective timeout without changing its execution contract. Agent-side line selection never modifies the recorded Result, Error, Status or ExitCode.

For intentionally long-lived service processes, an explicit no-timeout mode may be supported rather than forcing every service to die after an arbitrary number of hours/days.

The no-timeout mode must be explicit, not accidental.

---


## Executor design record

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 1. Purpose

MEŽS needs one durable execution mechanism for host shell/process work that survives the lifetime of the caller that requested it.

The immediate driver is the Agent system:

- Agent shell execution must not depend on the Agent API process staying alive;
- the Agent must be able to restart its own API process;
- the Agent UI must be able to inspect, kill and restart executions;
- shell execution history must remain available after API crashes/restarts;
- execution state must have one source of truth rather than being duplicated in Agent API memory/storage and a separate runner;
- the implementation must remain simple, auditable and independent from Agent business logic.

The chosen component is **`Mezhs.Executor`**.

`Mezhs.Executor` is a CLI application, not an HTTP API and not a long-lived central supervisor.

It stores durable execution state in SQLite through the shared LogSql/SQLite foundation, and uses short-lived CLI/controller invocations plus independently running execution-owner processes.

The design intentionally avoids a central daemon. A central daemon would itself become a single point of failure and would need its own lifetime, discovery, recovery and control protocol.

The core model is instead:

```text
caller
  |
  | Execute(...)
  v
Mezhs.Executor
  |
  +-- create durable execution row
  +-- spawn independent Mezhs.Executor Run <id>
  +-- return database PK immediately

caller may now exit or crash

Mezhs.Executor Run <id>
  |
  +-- atomically claim execution
  +-- start host shell/process
  +-- heartbeat
  +-- observe requested state changes
  +-- enforce timeout
  +-- persist result
  +-- exit

future caller
  |
  +-- Get / Wait / Kill / Restart / List
       against the same durable SQL record
```

The system should be understandable from its database rows and process behavior without requiring a hidden in-memory coordinator.

---

### 2. Core Invariant

The foundational invariant is:

> **One durable execution row represents one actual detached shell/process execution, and at most one `Run` process may own that execution at a time.**

The execution row is the durable source of truth.

The running `Mezhs.Executor Run <id>` process is the temporary runtime owner of that row.

The caller that requested the execution is not the owner of its lifetime.

This means:

- the caller may exit immediately after `Execute` returns;
- the Agent API may crash after starting a shell execution;
- a different process may later query the execution;
- there is no central supervisor process whose crash invalidates unrelated executions;
- unrelated executions are isolated from one another;
- one execution-owner crash affects one execution, not the entire execution subsystem.

---

### 3. What Counts as an Execution

An Executor execution is a **real host shell/process execution**.

It is not a high-level Agent conversation turn.

It is not an Agent reasoning cycle.

It is not a chat message.

For the Agent command protocol:

```text
<SH>
command 1
command 2
command 3
</SH>
```

is one Executor execution.

If an Agent response contains ten separate `<SH>...</SH>` blocks, those are ten independent Executor executions.

The Executor must not split one SH block into separate execution records per line.

The shell itself owns the semantics inside the block.

In particular, on Windows `cmd.exe` does not automatically stop a multiline block merely because an earlier command returns a non-zero exit code. If fail-fast behavior is desired, the shell text itself must express it (`&&`, `exit /b`, etc.) or shell semantics must be redesigned separately. Executor must not silently invent per-line control flow.

This distinction is important:

> **Executor records actual shell/process invocations, not conceptual Agent work.**

Agent conversation progress should be reconstructed from durable chat/messages plus the execution records referenced by those messages.

---

### 4. Independence and Dependency Direction

Executor should remain as independent from Agent/API business logic as practical.

The intended dependency direction is:

```text
Mezhs.Agent.Api
      |
      +------> Mezhs.Executor
      |
      +------> shared LogSql / SQLite foundation

Mezhs.Executor
      |
      +------> Mezhs.Console
      |
      +------> shared LogSql / SQLite foundation
      |
      +------> OS process APIs

Mezhs.Executor  -X->  Mezhs.Agent.Api
```

The important rule is:

> **The parent/consumer may know the child/tool; the child/tool must not know the parent application.**

Agent API is allowed to reference/use public Executor types.

Executor must not reference Agent API, Agent models, Agent services, Agent policies or Agent Web.

Executor may receive MEŽS execution context through environment variables because environment is part of the execution boundary, not an Agent API dependency.

Executor should remain usable directly by a human from a terminal.

---

### 5. Executor Is a CLI Application, Not an API

`Mezhs.Executor` should use the existing `Mezhs.Console` command framework where doing so remains natural.

It is intentionally a CLI application.

Its human-facing output should therefore be readable by a human first and machine-parseable second.

Do not introduce an HTTP server, local REST API, named-pipe API, daemon discovery protocol or service-control socket merely to query execution state.

SQLite is the durable coordination mechanism.

A caller can always launch the CLI and ask it for the current state.

---

### 11. Heartbeat

A running execution owner should update its heartbeat approximately once per second.

Heartbeat work must be independent of command progress.

A shell command that is blocked, sleeping or producing no output must still have a healthy heartbeat as long as the Executor runtime process itself is healthy.

Because `Mezhs.Console` command methods are synchronous, `Run` may internally use a dedicated thread, timer or equivalent background mechanism while the command method blocks waiting for the child process.

The implementation mechanism is secondary to the invariant:

> **Heartbeat must continue independently while the owned process is alive.**

The stale threshold should be comfortably larger than the heartbeat period to tolerate scheduling stalls, SQLite contention and transient machine load.

A value in the rough range of 5-10 seconds is reasonable for initial implementation evidence.

Do not introduce a separate heartbeat service/watchdog.

---

### 13. SQLite Owns Concurrency

No in-memory mutex, singleton daemon lock or cross-process .NET synchronization mechanism should be added merely to coordinate execution ownership.

SQLite already provides the required transactional serialization.

The code must use it correctly.

This is unsafe:

```text
SELECT Status
-> Created

later...
UPDATE Status = Running
```

Two processes could both read `Created` before either writes.

Instead ownership must be claimed atomically:

```sql
UPDATE Executions
SET Status = 'Running',
    StartedAt = @now,
    HeartbeatAt = @now
WHERE Id = @id
  AND Status = 'Created'
RETURNING *;
```

Exactly one `Run` process may receive the claimed row.

Any other `Run <same id>` invocation receives no row and must not execute the command.

The same principle applies to:

- stale-to-dead transitions;
- kill requests;
- terminal completion;
- restart lineage creation;
- recovery/idempotency constraints.

> **SQLite is the concurrency mechanism; conditional SQL transitions are how the application uses it.**

---

### 17. Process Ownership and Detachment

The detached execution runtime must survive the requesting caller exiting.

This is the original problem this component exists to solve.

Acceptance must therefore be demonstrated, not assumed.

Required behavior:

```text
process A calls Execute
process A receives id
process A exits completely

Run <id> and its owned child continue
```

Do not solve this with ad-hoc shell detachment such as:

- `start /b`;
- PowerShell background tricks;
- Task Scheduler as a launcher;
- arbitrary wrapper scripts.

Use direct process APIs.

Windows is the first concrete host that must work correctly because it is the current MEŽS host environment.

Cross-platform behavior may share abstractions where natural, but do not pretend Unix daemonization is solved if it has not been tested.

The exact process-creation flags should be chosen from evidence gathered by tests.

Do not add native Windows complexity merely because it exists. Add it only when the caller-exit/self-restart acceptance tests demonstrate the ordinary process API is insufficient.

---

### 18. Owned Child Process

`Run(id)` should start the actual host shell/process and remain alive while that child is alive.

The execution owner is responsible for:

- child start;
- working directory;
- environment/context;
- stdout/stderr capture;
- heartbeat;
- timeout;
- kill/restart observation;
- process-tree termination where required;
- final exit code/result persistence.

The owner must not start the child and immediately exit, leaving an unmanaged orphan.

A durable row plus a living owner is what makes execution understandable.

---

### 22. Shared LogSql / SQLite Foundation

Executor must use the shared LogSql/SQLite foundation for durable storage.

Do not create yet another independent SQLite owner inside Executor.

The storage boundary should keep generic database concerns separate from application semantics:

```text
shared LogSql / SQLite foundation
    path ownership
    connection opening
    WAL / busy timeout
    transactions
    migrations/schema mechanics
    generic SQL execution helpers

Mezhs.Executor
    execution schema
    execution state transitions
    execution queries
    process semantics
```

If the current LogSql code is not yet cleanly reusable from `main`, the implementation should extract the reusable storage mechanics required by Executor rather than copying stale branch code wholesale.

This is consistent with the existing TODO for a common SQLite/LogSql storage foundation.

Executor storage should use WAL and a reasonable busy timeout so heartbeat/read/control operations can coexist safely.

---

### 31. No Central Cleanup Service

Do not add a scanner that periodically walks all execution rows looking for stale heartbeats.

Do not add a long-lived Executor API merely to reconcile rows.

Do not add a scheduled maintenance task for normal state correctness.

`Get`, `List`, `Wait` and other real observers can perform lazy reconciliation.

If a stale record is never observed again, its stale label does not matter operationally.

Database retention/archival is a separate future concern and should not be mixed into lifecycle correctness.

---

### 32. Do Not Turn Executor Into a Generic Distributed Task Framework

Executor is generic enough to execute host shell/process work, but the first implementation should resist speculative framework features.

Do not add without demonstrated need:

- distributed nodes;
- remote execution;
- arbitrary worker pools;
- HTTP APIs;
- message brokers;
- priority queues;
- cron/scheduling;
- retry policies;
- exponential backoff frameworks;
- service profiles/groups;
- generic dependency graphs;
- health-check orchestration;
- container orchestration;
- Windows Service installation;
- process-manager YAML DSLs.

The strength of the design is its small invariant:

```text
SQL row
+
one independent owner process
+
one owned shell/process
```

Keep it that way until real use demonstrates another responsibility.

---

### 37. Engineering Sanity Check

This architecture is a **refactor of ownership**, not merely a local repair.

#### Is this the right place?

Yes.

Host process lifetime should not be owned by Agent API, PowerShell smoke scripts, Visual Studio launch profiles or arbitrary callers.

Executor is a sibling execution mechanism with one narrow responsibility.

#### Does another mechanism already own this?

Current Agent shell code directly owns `ProcessStartInfo`, output capture, timeout and process-tree termination.

That behavior should migrate/reuse into Executor rather than being duplicated.

Current AgentStore owns shell execution history.

That shell history should migrate to the Executor log rather than coexist as a second truth.

#### Is there a semantic owner?

Yes.

The durable execution row is the semantic owner of state.

The claimed `Run` process is the runtime owner while active.

#### Does this require async everywhere?

No.

Public CLI commands can remain synchronous to fit Console Base.

`Run` may internally use threads/tasks/timers where genuine concurrent waiting is required for heartbeat, output and child process monitoring.

#### What can break?

Key risks include:

- caller exit accidentally terminating the detached runtime;
- duplicate `Run` claims;
- lost association between Agent SH block and execution ID after API crash;
- stale heartbeat races;
- stdout protocol contamination;
- restart helper being killed with the process it is restarting;
- child process-tree leaks;
- timeout/kill races with natural completion;
- SQLite write contention from frequent heartbeats;
- Console return-object parsing bugs around multiline output/quotes/separators;
- accidental retention of a direct Agent shell path that bypasses Executor.

These must be tested explicitly.

#### Does it increase coupling?

Agent API gains an intentional dependency on Executor.

Executor gains no Agent dependency.

This is one-way parent/child coupling and is acceptable.

#### Is it bloated?

It should not be.

The design explicitly rejects a daemon/API, IPC system, scheduler, generic process manager and watchdog.

#### Can it be simpler?

SQLite replaces central in-memory coordination.

Lazy stale reconciliation replaces a watchdog.

The same executable replaces a separate worker program.

Environment context replaces a large Agent-specific command signature.

Console human-readable formatting replaces a separate JSON transport contract.

#### What invariant makes it correct?

One row, one owner, atomic claim, durable state.

#### Is it hard to misuse?

It should be, provided:

- `Run` accepts only an existing ID;
- claims are conditional/atomic;
- Agent has no second direct shell path;
- stdout results are deterministic;
- restart creates a new row rather than mutating history.

---

### 42. Guiding Principle

The Executor should stay boring.

Its job is not to understand why an Agent wants something executed.

Its job is to make one host execution durable, observable and independently owned.

The architecture should remain reducible to:

```text
one SQL row
    +
one independent owner process
    +
one owned shell/process
```

Everything else should exist only when required to preserve that invariant or to make the result safely usable by MEŽS.
