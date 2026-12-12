# Core API and persistence

`Mezhs.Api` is the reusable core HTTP/API composition. It owns the standard MEŽS services, initialization, exception pipeline and endpoint definitions. `Mezhs.Api.exe` is a thin host over that composition.

`Mezhs.Agent.Api` is a strict superset of the normal API: it hosts the same core composition in-process and then adds Agent policy, reasoning, execution and diagnostic behavior. It does not call a second `Mezhs.Api` process through HTTP. The standard MEŽS Web UI can therefore target either API host, while Agent Web requires `Mezhs.Agent.Api` because only that host exposes the Agent endpoints. Agent API loads Core `mezhs.yaml` and Agent `agent.yaml` independently. Core owns transport, storage and integration connections (including `workspace`, `defaultModel` and per-connection limits); Agent owns its configured listener, shell workspace, Agent SQLite, messages and policies. Agent API composes the one Core integration registry in-process, and `--mezhs-config` selects the Core YAML independently from Agent `--config`. Policies select a Core connection and may override its model default.

`Configuration` holds parsed YAML content. Section views share immutable memory. Merge and replacement operations return independent configurations. `YamlConfig` owns file loading, overrides and relative path resolution. `MezhsOptions` loads YAML at startup. Typed settings convert and validate values on access; unused keys are ignored. Services capture only their required typed values during composition. Initialization is not a live reload mechanism.

`Mezhs.Api` and `Mezhs.Agent.Api` are alternative API hosts, not cooperating services that should normally run over the same storage. When Agent capability is needed, run the Agent host instead of a second normal API host. Because the core message runtime is in-process, restarting the Agent host also interrupts in-flight model requests; those messages are failed on restart rather than blindly replayed. Detached `Mezhs.Console.Executor` shell work remains independently durable and is reconnected during Agent recovery.

`Mezhs.Sqlite` owns the generic SQLite connection foundation: path handling, WAL, busy timeout, foreign-key setup and schema helpers. `Mezhs.Console.Log.Sql` builds reusable SQL operations on that foundation. `ExecutorStore` goes through `LogSql` for SQLite access while retaining only execution-specific schema, queries and atomic state transitions; `AgentStore` uses the same `Mezhs.Sqlite` foundation directly for Agent-specific durable state. Core `ChatStore` uses a separate SQLite database for chats, messages, categories and remote state, importing retained legacy chat files once. `Mezhs.Console.Log.Shared` keeps the separate Notes/log-root semantics used by the log CLI rather than imposing them on Executor storage.

`StoredMessage.Data` holds optional opaque JSON from the completed `PromptResult`.
`MessageService` clones the value and stores it in the existing SQLite message
JSON row. Older rows without this field load with null. Core message detail and
history, and Agent message views, forward the same data without interpretation.
The Web hosts provide it to rich controls in the current message's React context,
separately from model-authored attributes and action authority.
