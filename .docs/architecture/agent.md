# Agent architecture

Agent responsibilities are split by semantic owner. `Mezhs.Agent.Api` owns policy, durable root reasoning/admission state, same-chat serialization and root cancellation. `Mezhs.Executor` owns host shell/process lifetime and durable shell execution history. Agent policy validates the concrete `SH` body before Executor receives it; Executor itself does not interpret Agent policy. Agent depends on Executor for shell execution, while Executor remains independent of Agent business logic.

SQLite is the source of truth for queued root Agent executions and admission capacity. Workers keep only a small in-memory wake signal, atomically claim eligible work, and enforce same-chat serialization before an execution becomes `Running`. Queued work survives Agent API restart. Work that had already started is requeued for reasoning recovery; previously launched `SH` blocks reconnect to their existing Executor rows using durable command identity rather than executing the host action again.

See [current Agent runtime](../specifications/current/agent-runtime.md) and [Executor](executor.md).

## Agent design record

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 4. Agent Chats

An agent chat is a normal MEŽS chat with additional orchestration information.

Important properties include:

- policy;
- source;
- execution state;
- source-specific metadata;
- command history;
- completion state.

Possible sources include:

- manual;
- assistant / child agent;
- scheduled;
- reminder;
- WhatsApp listener;
- Jira listener;
- future event sources.

These source names should not define the behavior themselves.

The **policy** defines behavior.

### 5. Policy-Driven Behavior

MEŽS uses the shared immutable YAML configuration container. `AgentOptions` loads YAML at startup and exposes typed policy settings. `InstructionsConfiguration` loads its optional sidecar. Values are converted and checked on access. `PolicyRegistry` compiles effective policy settings and instruction references before host startup. Compiled policies are independent of later root initialization. `AgentPromptBuilder` uses effective YAML templates and substitutes values without interpreting placeholders in inserted text.

Policies may define things such as:

- initial instructions;
- whether autonomous completion is required;
- allowed commands;
- denied commands;
- required successful commands;
- event wake-up rules;
- source-specific behavior;
- completion rules;
- execution limits.

The model may be informed about these rules in its prompt, but the model must never be trusted to enforce them.

**Policy enforcement happens in code.**

For command permissions:

- nothing should be implicitly allowed;
- `deny` overrides `allow`;
- unrestricted execution must be explicitly configured.

### 6. DONE Is a Lifecycle Signal

`DONE` has special meaning for autonomous chats.

It means:

> I claim that the work assigned to this execution is complete.

A policy may require `DONE`.

A policy may also require evidence before accepting `DONE`.

Example:

A WhatsApp agent may require at least one successful WhatsApp send operation.

If the model replies:

```text
DONE
```

without having sent the required message, the Agent should reject completion and return a policy error into the chat.

The model can then correct its actions and eventually issue `DONE` again.

Completion therefore depends on **what actually happened**, not on what the model says happened.

### 7. Execution History Is Truth

Every executable action must create an execution record.

The system should know:

- what command was requested;
- which chat requested it;
- which execution caused it;
- when it started;
- when it finished;
- exit status;
- result;
- parent execution;
- source of the original event.

If the model says:

> I sent the WhatsApp message.

that is irrelevant for policy enforcement.

If the execution history contains a successful `whatsapp send`, then it happened.

**Execution history is evidence.**

### 8. Shell Execution

The first generic agent capability should be shell execution.

The assistant may produce a clearly delimited block such as:

```text
<SH
dotnet test
SH>
```

or equivalent final syntax.

The Agent extracts the contents and passes them to the configured shell.

The shell contents should be treated as **opaque text**.

MEŽS should not attempt to implement another Bash, CMD or PowerShell parser.

This allows shell commands to naturally contain:

- pipes;
- redirection;
- multiline commands;
- Python;
- shell scripts;
- existing CLI programs;
- quoted arguments;
- compound expressions.

Nested MEŽS command blocks should not be supported. Invalid structure should produce a parse error instead of attempting clever recovery.

Multiple shell blocks may exist in one assistant response.

They should be executed deterministically in order.

### 9. Do Not Rewrite Shell Commands

The Agent should avoid modifying the shell command generated by the model.

This is particularly important for execution context.

Instead, context should be provided **out of band**.

When the Agent creates a child shell process, it provides process-level environment variables through `ProcessStartInfo.Environment`.

For example:

```text
MEZHS_EXECUTION_ID
MEZHS_PARENT_EXECUTION_ID
MEZHS_CHAT_ID
MEZHS_CORRELATION_ID
MEZHS_SOURCE
```

Exact fields remain an implementation detail.

The command itself remains unchanged.

Child processes inherit the shell environment naturally on both Windows and Linux.

Applications unaware of MEŽS simply ignore these environment variables.

Applications built using the MEŽS console framework can recognize them automatically.

### 10. Parallel Execution and Context Isolation

A single Agent service may process many chats simultaneously.

It must never mutate its own global process environment to set chat context.

Instead, every shell execution gets its own `ProcessStartInfo`.

Therefore:

```text
Chat A
  -> Shell process A
       MEZHS_EXECUTION_ID=A123

Chat B
  -> Shell process B
       MEZHS_EXECUTION_ID=B456
```

These environments are independent even though both shells were launched by the same Agent process.

This is the normal OS process model and provides natural execution-context isolation.

### 15. Execution Context

Applications built on the console framework should automatically detect when they are running underneath MEŽS.

The application author should not need to explicitly add parameters such as:

```text
--chat-id
--execution-id
--source
```

to every business command.

The framework reads execution context from inherited environment variables and makes it available through an execution-context abstraction.

The business method therefore remains simple.

The same binary can still be executed manually from a terminal, in which case no MEŽS execution context exists.

### 16. Causality and Audit Trail

Every execution should belong to a causal chain.

Conceptually:

```text
WhatsApp message
    ↓
WhatsApp listener event
    ↓
Agent execution
    ↓
Shell execution
    ↓
log application
    ↓
created reminder
```

Each level should know its parent execution and overall correlation identifier.

This makes it possible to answer:

> Why does this record exist?

or:

> What caused this message to be sent?

without reconstructing the answer from timestamps and guesses.

Operating-system process parent IDs may be useful diagnostic information, but MEŽS's own execution identifiers are the authoritative lineage.

### 33. Child Agents

One agent may eventually create another agent execution.

A child agent should use the same infrastructure as every other agent.

Its source is simply another agent execution.

The causal chain must preserve:

- parent execution;
- originating conversation/event;
- child policy;
- resulting commands.

There should not be a separate architectural mechanism specifically for "agent spawning."

### 35. Agent Dashboard

The Agent Dashboard should eventually provide a clear operational view of the whole system.

Likely concepts include:

- active executions;
- queued executions;
- completed executions;
- failed executions;
- policies;
- listeners;
- reminders;
- schedules;
- child agents;
- execution history;
- causal chains;
- chats;
- command results.

This dashboard is primarily an operational tool.

The ordinary MEŽS web interface remains a generic chat application.

### 39. Transparent State Over Hidden Intelligence

MEŽS should prefer state that can be inspected.

Important information should live in:

- YAML configuration;
- ordinary rule files;
- text logs;
- SQLite databases;
- execution history;
- chat history.

The system should avoid making critical behavior depend on invisible or ephemeral assumptions inside prompts.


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
