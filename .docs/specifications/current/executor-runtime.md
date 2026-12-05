# Executor runtime

Executor owns host process lifetime and durable execution history. Agent validates policy before invocation. See [Executor architecture](../../architecture/executor.md) and [CLI reference](../../reference/executor-cli.md).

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

For ordinary Agent SH work, Agent policy/runtime may choose a tighter timeout than the Executor default.

For intentionally long-lived service processes, an explicit no-timeout mode may be supported rather than forcing every service to die after an arbitrary number of hours/days.

The no-timeout mode must be explicit, not accidental.

---
