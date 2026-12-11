# External events and domain tools

See the source and current product specifications before assuming that every historical design example is available in the current revision.

## Domain and event design record

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 18. Persistent Logs as Explicit Memory

Chat history should not be treated as the only long-term memory of the system.

MEŽS should have explicit logging applications.

Two initial forms are envisioned:

#### Text Log

Human-readable persistent information backed by a text file.

Useful for:

- notes;
- activity logs;
- diaries;
- simple historical records;
- manually inspectable domain data.

#### SQL Log

Structured persistent information backed by SQLite.

Useful for:

- measurements;
- production records;
- aggregations;
- searching;
- statistical analysis;
- structured history.

Both should use the common console framework.

### 19. Named Domain Logs

Logs should be able to represent specific domains.

Examples:

```text
wine-production
egg-harvest
greenhouse
server-maintenance
personal-notes
```

Each log owns:

- its data;
- its rules file.

For example:

```text
wine-production/
    data.txt
    rules.txt
```

or:

```text
egg-harvest/
    data.sqlite
    rules.txt
```

The exact storage layout is not yet important.

The conceptual ownership is.

### 20. Plain-Language Rules Belong Beside the Data

Each domain log may have a plain-language rules file.

These rules may be extremely specific.

Example for egg production:

> After inserting a row, check whether the previous day has an entry. If it does not, calculate the average between the closest previous known day and the newly inserted value and insert an estimated row for the missing day.

Example for wine production:

> A newly started wine should normally be transferred after three to five days. If a transfer is logged before the reminder runs, cancel the pending first-transfer reminder.

These rules do not need to become C# algorithms.

They are domain knowledge intended for agent reasoning.

### 21. Tool Results May Return Rules

A log command should not necessarily return only:

```text
OK
```

It may return:

```text
Record added successfully.

Rules for this log:
...
```

The simplest initial implementation may simply return the complete contents of the log's rules file after relevant commands such as `add`.

The agent then determines whether those rules imply further work.

Examples:

- insert a missing record;
- create a reminder;
- cancel an existing reminder;
- run another query;
- notify someone.

This creates a useful feedback loop:

```text
agent
  ↓
log add
  ↓
result + domain rules
  ↓
agent reasoning
  ↓
additional actions
```

### 22. Rules Should Remain Inspectable

Plain-language rules should be stored in ordinary files that a human can open, read and edit.

The architecture should prefer transparent behavior over invisible prompt engineering.

If an agent performs a surprising action, it should be possible to inspect:

- the event;
- the chat;
- the commands;
- their results;
- the applicable policy;
- the domain rules.

The system should be explainable by looking at its artifacts.

### 23. Reminders Are Events

A reminder should not require an entirely separate agent architecture.

A reminder is a scheduled future event.

When its time arrives, it wakes or creates an agent execution according to its policy.

Conceptually:

```text
Reminder
    time
    policy
    payload
    source context
    status
```

The same event-processing model used for WhatsApp can process reminders.

### 24. Domain Rules Can Create and Cancel Reminders

Reminders may be derived from domain activity.

Example:

The user logs:

> Started blackcurrant wine batch 7.

The wine agent sees the wine rules and creates a reminder for the appropriate transfer window.

Later the user logs:

> Transferred batch 7.

The rules indicate that the outstanding reminder has already been satisfied.

The agent removes or completes the reminder before it triggers.

This gives the desired interaction:

**The human records reality.  
The system derives what needs to happen next.**

The human should not be required to manually maintain every corresponding reminder.

### 25. WhatsApp Architecture

WhatsApp should be divided into three layers.

#### WhatsApp Gateway

A Node.js application owns communication with WhatsApp.

It should remain a relatively thin integration layer.

Its responsibility is sending and receiving WhatsApp information.

It should not contain MEŽS agent reasoning.

#### WhatsApp Console Application

A console utility exposes WhatsApp operations through the common command framework.

Examples may include:

```text
whatsapp message send ...
whatsapp message get-last --count 10
```

The exact syntax is not yet final.

From the Agent's perspective, WhatsApp is simply another CLI capability.

#### WhatsApp Listener

A listener watches configured WhatsApp conversations and generates events according to its policy.

The listener decides whether a message should wake an agent.

### 26. WhatsApp Listener Configuration Is the Unit of Behavior

There should not be one universal "WhatsApp behavior."

Each configured listener has its own policy.

A listener may correspond to:

- a WhatsApp group;
- a direct conversation;
- another future WhatsApp target.

Examples:

A home-assistant group may wake on essentially every human message.

A machine-management group may react only to messages targeted at a particular machine or at all machines.

A direct conversation may have different rules again.

Thus:

**The policy attaches to the listener instance, not to WhatsApp globally.**

### 27. Agent Identity and WhatsApp Prefixes

Sender identity cannot always be used to prevent feedback loops.

In particular, the WhatsApp account used by MEŽS may also be the user's own account.

Therefore outgoing agent messages need an explicit identity marker.

Each target machine or listener may define a unique identity or name.

The WhatsApp console utility automatically prefixes outgoing messages using that identity.

For example:

```text
[HOME] Watering reminder has been created.
```

or some future configurable syntax.

The LLM does not manually manage the prefix.

The WhatsApp layer applies it automatically.

Listeners can then recognize messages produced by themselves and avoid responding to them again.

For multi-agent groups, prefixes can also act as addressing identities.

### 28. Targeting Multiple Machines

A group may contain several MEŽS-controlled machines or agents.

Messages may target:

- one specific machine;
- several machines;
- all machines.

The exact addressing syntax remains open.

Each listener should determine whether the incoming event is intended for it before spawning work.

This prevents every agent in a shared group from reacting to every message.

### 29. External Events Must Be Idempotent

A previous failure mode demonstrated the danger of repeatedly processing the same incoming event.

Therefore:

**An external event must never create unlimited duplicate agent executions.**

WhatsApp message handling must record processing progress durably.

The CLI/listener abstraction should guarantee deterministic message retrieval.

A listener should know which WhatsApp message it has already processed and must not repeatedly spawn agents for that same message.

The precise implementation may use a small database/checkpoint structure, but the invariant is more important than the storage technology.

### 30. WhatsApp Context Retrieval

A single WhatsApp message may not contain enough context for an agent.

When an agent wakes because of a message, it should normally receive several recent messages.

The WhatsApp console utility should support something equivalent to:

```text
message get-last --count 10
```

and possibly later:

- offset;
- before;
- after;
- pagination or another history mechanism.

A policy determines the default amount of context.

If the agent needs more, it can explicitly request more through the WhatsApp CLI.

The initial prompt does not need to contain the entire lifetime of the group.

### 31. One Active Execution Per Listener Instance

By default, a WhatsApp listener instance should allow only one active agent execution at a time.

Suppose a user sends:

> Log X.

While the agent is working, the user sends:

> No, I meant X plus one.

The second event should not start a parallel agent that races the first one.

Instead:

```text
message 1
    ↓
execution 1 running

message 2 arrives
    ↓
queued

execution 1 finishes
    ↓
execution 2 starts with updated context
```

The second execution can inspect what execution 1 actually accomplished and make the correction.

This provides deterministic behavior and avoids overlapping writes and contradictory replies.

The unit of serialization is the **configured listener instance**, commonly a WhatsApp group or direct chat.

### 32. Event-Driven Agents, Not Permanently Running Agents

Chats are persistent.

Agent executions are temporary.

An agent wakes because something happened:

- a human sent a message;
- a reminder became due;
- a schedule fired;
- Jira changed;
- another agent spawned it;
- a manual user started it.

It reasons, executes commands, and eventually becomes idle or completes.

The system should therefore be designed around:

```text
persistent conversation
+
discrete executions
+
events that wake executions
```

rather than one permanently running thread per agent.

### 34. Schedules

Recurring schedules are another event source.

Examples:

- every Monday;
- every morning;
- every hour;
- one particular future time.

When fired, the schedule creates an event and invokes the configured policy.

Scheduling should eventually be visible and manageable from the Agent Dashboard.
