# Agent recovery

## Agent and Executor recovery design

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 23. Executor Is the Source of Truth for Agent Shell Execution History

Once migrated, Agent API must stop maintaining a second shell execution table/state machine.

Today the Agent API stores execution records itself and the Agent Web reads those records for execution history.

That ownership must move.

The intended model becomes:

```text
chat/messages
    = conversation truth

Executor SQL execution log
    = host shell/process execution truth

Agent API
    = policy/orchestration + projection of those durable sources

Agent Web
    = UI projection through Agent API
```

The Agent UI should not display shell state from an AgentStore copy that can disagree with Executor.

If the UI says execution `381` is running, that claim should ultimately come from Executor's durable row.

If it says execution `381` exited with code 1, that evidence should come from Executor's durable row.

Agent API may map Executor records into an API-specific view, but it must not recreate a second lifecycle owner.

---

### 24. Agent Recovery After API Crash/Restart

The Executor design is only valuable to the Agent if Agent API can recover from losing its in-memory execution loop.

Eventually Agent API should be able to recover all active conversations.

The first implementation may focus on the current Agent UI/manual-chat path, but it should establish the recovery model rather than making recovery impossible.

On Agent API startup/recovery:

1. load durable chat/message state;
2. identify the unfinished/latest conversation work;
3. inspect the last assistant response and its executable command blocks;
4. reconnect each SH block to an existing Executor execution when one was already created;
5. query Executor state/result by ID or durable correlation metadata;
6. if the execution is still running, continue waiting/observing rather than launching a duplicate;
7. if terminal, feed the stored result back into the Agent loop;
8. if dead/failed, handle that terminal evidence explicitly;
9. only create a new execution when no existing execution corresponds to that SH block.

#### Crash window that must be considered

There is a dangerous window:

```text
Agent API asks Executor to create execution #381
Executor successfully starts it
Agent API crashes before persisting/using "381" in its next durable message
```

Recovery must not blindly run the same SH block again.

Therefore the durable execution record needs enough correlation to identify the originating command independently of transient Agent memory.

A strong correlation key for Agent-launched SH work is conceptually:

```text
ChatId
TriggerMessageId
CommandIndex
```

The exact schema may differ, but recovery should be idempotent around this identity.

A partial unique index/conditional creation may be appropriate so two recovery paths cannot create duplicate executions for the same executable command block.

This is an application of the same rule used elsewhere:

> **Use the database constraint/transaction to enforce identity, not a hopeful read-before-write check.**

---

### 25. Agent Self-Restart

Agent API self-restart is a first-class use case, not an accidental side effect.

A valid sequence should be possible:

```text
Agent API is currently running under Executor execution 500

Agent decides/receives request to restart itself

Agent policy approves required SH/action

Executor restart infrastructure creates replacement execution 501

old Executor owner terminates Agent API process

replacement Agent API starts under execution 501

new Agent API loads durable chat/messages

new Agent API reconnects to any unfinished shell execution IDs

Agent continues from durable state
```

The new API process must not depend on the old API process remaining alive long enough to complete the restart.

The restart handoff therefore belongs outside the process being restarted.

The execution owner is the natural surviving process boundary.

---

### 33. Relationship to Existing Agent Execution Storage

Current Agent API has an `Executions` persistence model that includes both Agent and Shell execution records and owns queued/running/cancel/completion transitions.

That model must be reconsidered during migration.

The desired end state for **shell/process execution history** is one source of truth: Executor.

Do not keep a second copied shell record merely because the old UI/API expects one.

Agent-specific conversation lifecycle that remains genuinely necessary should be represented by chat/message state or a clearly separate Agent concept, not by duplicating Executor shell state.

The migration should simplify the current Agent model rather than add Executor beside it and leave both active indefinitely.

---

### 34. Agent UI Requirements

Agent UI must be able to:

- list shell executions for a chat;
- see current status;
- see elapsed/running state;
- see command text;
- see output/error;
- see exit code;
- see terminal failure/dead/timeout state;
- kill a running execution;
- restart an execution and receive/follow the new ID.

The UI may continue polling Agent API.

Agent API may in turn invoke Executor CLI/read shared durable data as appropriate, but the status shown must ultimately be derived from Executor truth.

UI actions should not directly manipulate SQLite from the browser.

---

### 35. Restart Lineage in UI

Restart creates a new execution ID.

The UI should not pretend the old execution changed identity.

Example:

```text
381  Killed
  restarted as -> 382

382  Running
  restarted from -> 381
```

The exact visual treatment can remain simple, but durable lineage should be preserved if the schema can support it cleanly.

This makes execution history auditable and avoids erasing evidence.

---

### 36. Recovery and Idempotency Are More Important Than In-Memory Convenience

Whenever the implementation has a choice between:

```text
"we remember this in memory"
```

and:

```text
"we can prove/recover this from durable identity/state"
```

prefer the durable form for execution ownership and Agent recovery.

That does not mean every temporary detail belongs in SQL.

It means the facts required to avoid duplicate host actions after a crash must be durable.

A restarted Agent must not execute a destructive SH block twice merely because its previous process died after launching the first copy.

---
