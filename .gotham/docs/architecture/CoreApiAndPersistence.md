# Core API and persistence

`Mezhs.Api` owns reusable Core HTTP/API composition, standard services, initialization, exception pipeline and endpoints. `Mezhs.Api.exe` is a thin standalone host. `Mezhs.Agent.Api` hosts the same Core composition and one integration registry in-process, adding Agent policy, reasoning, execution and diagnostics. It does not call a separate Core API over HTTP.

These are alternative API hosts; do not normally run both against the same storage. Standard Web can target either; Agent Web requires Agent API. Restarting Agent interrupts in-flight Core model requests, which fail on restart instead of being blindly replayed. Detached `Mezhs.Console.Executor` shell work remains independently durable and reconnects during Agent recovery.

Core owns transport, storage and integration connections (including `workspace`, `defaultModel` and per-connection limits). Agent owns its listener, shell workspace, Agent SQLite, messages and policies. Policies select a Core connection and may override its default model. Agent loads Core `mezhs.yaml` and Agent `agent.yaml` independently; `--mezhs-config` selects Core configuration independently of Agent `--config`.

`Configuration` holds parsed YAML with section views sharing immutable memory; merge and replacement return independent configurations. `YamlConfig` owns loading, overrides and relative path resolution. `MezhsOptions` loads YAML at startup. Typed settings convert and validate on access, unused keys are ignored, and services capture only required typed values during composition. Initialization is not live reload.

`Mezhs.Sqlite` owns SQLite path handling, WAL, busy timeout, foreign-key setup and schema helpers. `Mezhs.Console.Log.Sql` builds reusable SQL operations on that foundation. `ExecutorStore` uses LogSql for SQLite access while owning execution-specific schema, queries and atomic state transitions; `AgentStore` uses Mezhs.Sqlite directly for Agent state. Core `ChatStore` uses a separate database for chats, messages, categories and remote state, importing retained legacy chat files once. `Mezhs.Console.Log.Shared` retains separate Notes/log-root semantics for the log CLI.

`StoredMessage.Data` holds optional opaque JSON from `PromptResult`. `MessageService` clones and stores it in the existing SQLite message JSON row; older rows load with null. Core message detail/history and Agent message views forward it without interpretation. Web hosts provide it to rich controls in the current message's React context, separately from model-authored attributes and action authority.
