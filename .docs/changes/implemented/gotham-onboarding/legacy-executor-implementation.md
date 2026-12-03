# Original Executor implementation record

Historical implementation sequence and acceptance targets from the former Executor manifesto. These are not test results for this revision.

### 38. Implementation Sequence

The next coding task should stay on the same `executor-foundation` review branch and should roughly proceed in this order, adjusting only when implementation evidence demands it.

#### Phase 1: Console Base return-object foundation

- add `ReturnObjectBase` or equivalent reusable abstraction;
- implement human-readable `Property: value` formatting;
- implement typed parsing using existing Console parser/binder semantics;
- implement enumerable separator formatting/parsing;
- add strong round-trip tests including multiline/separator edge cases;
- ensure stdout/stderr behavior remains deterministic.

#### Phase 2: Shared LogSql/SQLite reuse

- identify/extract the reusable SQLite/LogSql ownership required by Executor;
- do not copy stale branch code wholesale;
- establish WAL/busy timeout/transaction behavior;
- keep generic database mechanics independent from Agent semantics.

#### Phase 3: Executor durable model

- add `Mezhs.Executor` project;
- define `Execution` public return type;
- create schema/migrations;
- implement integer PK IDs;
- implement atomic claim/state transitions;
- implement Get/List/Wait lazy stale reconciliation.

#### Phase 4: Process runtime

- move/reuse shell invocation semantics from current Agent Shell implementation;
- implement Execute -> detached Run <id>;
- implement heartbeat;
- implement timeout;
- implement output capture;
- implement KillRequested observation/process-tree termination;
- verify caller-exit independence.

#### Phase 5: Restart

- implement new-row restart semantics;
- preserve lineage;
- solve self-restart handoff so replacement survives termination of old child tree;
- test Agent-API-like long-lived child restart.

#### Phase 6: Agent integration

- route SH exclusively through Executor after policy validation;
- remove direct shell process start from Agent API;
- remove/replace duplicate AgentStore shell execution persistence;
- map Executor public execution records into Agent API/Web views;
- preserve command-result evidence behavior;
- add kill/restart UI/API wiring.

#### Phase 7: Recovery

- recover unfinished UI/manual Agent conversation on API startup;
- reconnect existing SH blocks to execution rows using durable ID/correlation;
- wait/read terminal result instead of rerunning completed/in-progress shell work;
- establish idempotent correlation constraints;
- later generalize from current UI/manual path to all active Agent conversations.

---

### 39. Acceptance Tests

The feature is not done merely because unit tests pass.

The acceptance suite must reproduce the lifecycle problems this design exists to solve.

#### Detached execution survives caller exit

1. process A invokes `Execute` for a command that stays alive long enough to inspect;
2. A receives ID;
3. A exits completely;
4. process B invokes `Get(id)`;
5. execution remains healthy/running;
6. result eventually completes normally.

#### Atomic claim

1. create one `Created` execution;
2. launch two `Run <same id>` processes concurrently;
3. exactly one owns/executes the command;
4. the command side effect occurs exactly once.

#### Heartbeat/dead reconciliation

1. start execution;
2. verify heartbeat advances;
3. terminate runtime owner abnormally;
4. do nothing for a while;
5. verify no global watchdog is required;
6. call `Get`/`List`;
7. verify stale active row becomes `Dead` conditionally.

#### Kill

1. start long-running execution;
2. call `Kill(id)`;
3. verify durable state becomes requested;
4. owner observes request;
5. owned process tree terminates;
6. final state becomes `Killed`.

#### Restart

1. start long-running execution;
2. call `Restart(id)`;
3. receive new ID;
4. verify old history remains;
5. old owned process stops;
6. replacement starts from stored definition;
7. replacement has different PK;
8. lineage is visible.

#### Self-restart

Use a child process that behaves like Agent API:

1. it is running under Executor;
2. from inside that application context trigger Executor restart of its own execution;
3. old application exits/is terminated;
4. restart infrastructure survives;
5. replacement process starts successfully;
6. no dependency on old application remains.

#### Console return-object round trip

Test `ToString`/Parse for all Executor return types and edge values.

#### Agent crash recovery

1. Agent launches SH execution;
2. execution row exists and runs;
3. kill/restart Agent API before result is incorporated;
4. new Agent API loads durable conversation;
5. finds existing execution rather than launching duplicate;
6. obtains result/status;
7. continues Agent conversation.

#### Policy boundary

Audit/test that Agent API shell execution after migration has no direct host shell start path outside Executor.

---

### 40. Non-Goals for the First Implementation

The first Executor implementation is not intended to provide:

- remote execution;
- a generic service manager UI;
- automatic crash restart policies;
- distributed workers;
- arbitrary scheduling;
- an HTTP control API;
- a central daemon;
- permanent background watchdogs;
- automatic cleanup/retention policy;
- process health probing beyond owner heartbeat;
- application-specific readiness checks;
- a generic dependency graph between services;
- cross-machine locking;
- a replacement for OS user/security permissions.

These can only be introduced later if real use demonstrates they are necessary.

---

### 41. Definition of Done

The Executor foundation is complete when all of the following are true:

- `Mezhs.Executor` exists as a CLI application;
- execution IDs are SQLite integer primary keys;
- `Execute` creates durable execution and returns the ID without waiting;
- independently spawned runtime survives caller exit;
- runtime atomically claims one row;
- runtime executes the host shell/process using preserved semantics;
- runtime heartbeats roughly once per second;
- execution timeout is enforced;
- `Get` and `List` lazily reconcile stale active executions to `Dead`;
- `Wait` observes without accidentally killing;
- `Kill` operates through durable requested state and owner observation;
- `Restart` creates a new ID and preserves history;
- self-restart handoff survives termination of the application being restarted;
- Executor uses shared LogSql/SQLite infrastructure rather than a duplicate SQLite owner;
- Console Base supports human-readable typed return-object serialization/parsing;
- Agent API validates policy before Executor invocation;
- Agent API no longer directly starts arbitrary host shells;
- Agent shell execution history has Executor as its only source of truth;
- Agent UI can inspect and control Executor-backed shell executions;
- at least the current Agent UI/manual conversation can recover after Agent API restart without duplicating an already-started SH execution;
- strong lifecycle/integration tests demonstrate these invariants;
- the full diff has been reviewed against `.agents` sanity questions;
- the review branch remains unmerged until explicit post-review approval.

---
