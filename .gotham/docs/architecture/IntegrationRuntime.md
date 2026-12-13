# Integrations architecture

## Browser connection parallelism

`BrowserIntegrationBase` is the sole admission owner for browser model sends. It emits a separate transient blocked/admitted signal only when capacity or positive start spacing actually delays a send. `MessageService` binds this to the exact user message ID, and `AgentWorker` associates the active Agent send with its root execution. The Agent API overlays effective `Waiting` (orange dot) only while that running message is admission-blocked; durable root status remains `Running`. Provider-reported `waiting`/thinking/progress is message detail only, never an Agent global status. The association and admission flag clear after admission or send exit. Independently running Core/Agent processes do not aggregate permits; use the Agent host for shared chat/Agent sends.

Each `connections[].limits` accepts `maxParallel` (default 1, explicit 0 means unlimited local active sends) and `minInterval` (integer milliseconds; default 0, no start spacing). The same limiter covers authenticated and guest providers. The spacing gate measures monotonic time between local admissions, not the time when an external provider accepts a prompt. `MessageService` already orders locally active sends within one ChatId; different ChatIds can overlap when the connection's limit permits it.

One Electron main process belongs to each browser connection. An account connection shares its authenticated Chromium session but routes each ChatId to its own BrowserWindow/renderer. A guest connection reuses its Electron main process while each model turn uses a fresh, ephemeral Chromium session and window, without carrying guest cookies or local storage to later turns. Operation IDs route local status, progress and results. Cancelling an operation retires only its affected context (best effort), never the shared Electron process or peer ChatIds. A locally cancelled turn can have an unknown remote outcome; there is no implicit replay or guarantee that the provider stopped computation.

`BrowserAccountSession` uses a short shared-host state lock and a separate per-account login gate; only one interactive login starts for concurrently waiting chats, and existing sends can cancel while login waits. Closing the login window ends that attempt without replaying a provider request. It does not serialize full model turns. It preserves `transport.idleMinutes` warm-host shutdown and tracks currently active sends. An Agent root execution temporarily retains its selected connection's browser context through model → shell/wait → model cycles without consuming a model-send permit during shell work; terminal execution releases that connection's retention best effort. Overlapping Agent finalization preserves a context retained by another execution. Successful ordinary account-chat windows remain warm for subsequent turns, with up to eight idle contexts per account connection. Each expires independently after transport.idleMinutes, and the least recently used idle context is retired when the cache fills. Active and Agent-retained contexts are excluded from eviction. Failed or cancelled contexts retire after their final active use; the final Agent owner releases its context. Setting idleMinutes to zero disables ordinary context caching and continues to disable host idle shutdown. Guest contexts remain ephemeral. The shared Electron host remains subject to its configured idle shutdown.

Model selection and effort are passed with each ChatGPT preparation and turn. MEŽS no longer mutates the account-level last-used model preference. Live provider verification of this change is pending.

## Typed runtime contracts

The connection-scoped `IntegrationRegistry` constructs `IntegrationBase` providers.
`MessageService` persists the integration-generated outgoing user ID **before**
submission and passes an immutable per-turn `ChatContext` and `PromptRequest`
into `PromptWithRecoveryAsync`. `ChatContext.GetHistoryAsync` queries Core-owned chat
history on demand, including messages from other connections; integrations
must not open Core storage directly. The `PromptResult` gives Core the
assistant ID, complete reply text, returned model, optional provider
conversation/parent identifiers, deep link, output files, and optional JSON `Data`.
The producer must return independent, bounded data for the selected reply only,
including only relevant current-turn tool evidence. Do not include unrelated or
sensitive provider metadata. Core does not interpret this data. Existing providers
can omit it; native citation evidence extraction is a separate producer task.
Core retains
remote continuation state per local chat and connection, including legacy
remote parent IDs; it does not replace persisted local chat IDs.

`BrowserIntegrationBase` retains the single admission owner described above.
`BrowserAccountIntegrationBase` uses the existing shared
`BrowserAccountSession` for authenticated prompting, account login, models,
diagnostics, and Agent context retention. Guest browser integrations use
short-lived anonymous contexts, never the persistent account session.
`ApiIntegrationBase` and `LocalModelIntegrationBase` remain placeholders
until concrete implementations need them. The public integration contract
uses direct model/login/diagnostic methods, not the former capability-module
wrappers. `AllowFiles` gates input attachments; output files do not require
an output capability flag.

Each provider returns the executed model when available, or the best known
current/selected model otherwise. A UI warning compares an explicitly
requested non-default model with the integration-returned model through
persisted reply parent IDs; it never changes the user selection, retries a
prompt, or represents a selected model as independently verified execution.

`IntegrationHttpClient` owns typed GET/POST/PATCH request encoding, response
interpretation (JSON and C# SSE/NDJSON helpers), response-size limits, and
single-dispatch/no-implicit-replay semantics. This is composed by the
lightweight `ApiIntegrationBase` through ordinary `HttpClient`, and by
`BrowserHttpExecutor` through the existing `IChatBrowserTransport`. The
browser operation `typedHttp` executes same-origin `/backend-api/` calls
inside the Electron-owned authenticated session, without duplicating
cookies, authorization or session ownership.
Streaming HTTP response bodies are incrementally framed as bounded SSE/NDJSON
events inside Electron and delivered in order to C# while the request is active.
An acknowledged, bounded event queue provides backpressure separately from
best-effort progress snapshots; invalid frames and delivery failures fail
explicitly. Headers-only GET probes are available when an endpoint needs only the response status.
Shared signed binary transfer enforces destination/header validation, credential
separation, redirect rejection and bounded upload/download streaming.

`HttpAccountIntegrationBase<TEndpoints>` executes endpoint-defined account turns, including the shared model catalog cache, stream completion, and endpoint-selected reconciliation. ChatGPT Account models and projects use typed HTTP and C# normalization. ChatGPT completes eligible turns from the stream and uses one exact-turn conversation read when reconciliation or project verification is necessary. Grok retains its native browser operations.
ChatGPT Account prompt preparation, submission mapping, stream interpretation, reply
ancestry, citation handling, file processing and final conversation recovery
are implemented in C#. The provider-specific JavaScript that remains owns
authenticated browser fetch, request-local native Sentinel/conduit preparation
and required browser-page security hooks. Uncertain prompt submissions are
never automatically replayed. Isolated concurrent distinct-model requests
previously returned the requested model IDs and independent replies with the
account preference PATCH still present. Equivalent live verification without
the PATCH is pending. Reported model IDs do not independently establish the
model used by the provider.

## Provider request history

Electron observes Chromium HTTP at the session level. It installs the observer before loading provider modules and observes new sessions as Electron creates them. This covers renderer and main-process requests, including authentication, signed transfers, and page assets, without a provider choosing to log a call. Direct C# provider HTTP uses the Core-created observed HTTP handler. The Core build checks provider egress before fingerprinting referenced provider artifacts. The registry admits only assemblies matching those fingerprints.

Browser provider modules declare the routes eligible for labeling and renderer turn attribution. Electron checks them against the provider module's existing home origin. Direct HTTP endpoint definitions can supply a fixed route template through local request metadata. Both transports use generic labels for requests without an approved route.

Core stores sanitized request metadata in `chats.sqlite`. Each observed redirect hop has a row. A conversation POST and its response stream share a row. Chromium's internal transport retries can share one request ID, so history represents the hops Electron exposes. The recorded HTTP status remains visible when body processing or provider validation fails. A verified turn uses its existing message ID. Other requests use their capture epoch's connection reference. Prompts, replies, credentials, headers, query strings, and raw bodies stay out of request history.

The provider history stream is independent of invoke polling. A bounded Core writer processes the observations off the provider dispatch and Electron control paths. A temporary capture start marker survives a Core exit while SQLite is locked. Core removes it after inserting the capture epoch and reconciles stale markers on restart. Core persists the committed sequence and records incomplete intervals when it detects lost updates or a capture ends without confirming its final sequence. Missing evidence does not establish that a request was never sent. The [Agent Web entry point](AgentToolsAndCommandProtocol.md#request-history) describes the user-facing view.


## Current runtime contracts

This section describes current integration behavior.

- One integration instance per configured connection; immutable per-chat prompt contexts. Core owns chats, local messages, remote continuation mappings, history and persistence. Provider-generated outgoing IDs are persisted before submission, and reply parent IDs are retained. Existing local IDs, chat links, files and history are preserved.
- `ChatContext.GetHistoryAsync` selects chronologically ordered Core messages across connections by nullable limit/offset and oldest/newest direction, without providers opening SQLite directly.
- Integrations return a best-known executed/current/selected model. A warning appears when an explicit non-default requested model differs from the same-connection reply's returned model, without retry or automatic reselection; a selected-model fallback is not a provider verification.
- The direct integration model/login/diagnostic contract replaces legacy capability modules. `AllowFiles` gates input attachments; output files are handled without a capability flag. The API base remains lightweight and can expose the ordinary HttpClient-backed typed HTTP adapter; the local-model base remains a placeholder.
- Browser integration owns connection `limits.maxParallel` and `limits.minInterval`; local ChatId sends remain serialized. Browser account integrations reuse the shared authenticated Electron host, per-chat windows and account session; guest contexts are ephemeral. Agent retains/releases its chat context across shell waits. Cancellation never automatically replays an uncertain send.
- Browser integrations expose `StopAsync(chatId, messageId)` against the already-running Electron operation. On prompt-token cancellation the Electron transport requests one bounded provider stop **before** local operation cancellation/context retirement. The stop result distinguishes `NotActive`, `Unsupported`, `Attempted` and `ProviderConfirmed`; no provider-confirmed outcome is claimed without observed acknowledgement. ChatGPT Account uses an AbortSignal on its signed POST/stream and state polling; ChatGPT Guest, Grok and Gemini attempt their existing per-window stop controls. These are best-effort attempts, not evidence that remote generation stopped; ambiguous prompts are not retried. Scoped stop never creates a new authenticated host or changes admission Waiting.
- ChatGPT Guest, Gemini Guest and Grok Account retain existing DOM behavior pending a separately scoped provider-protocol refactor.
- `IntegrationHttpClient` supplies typed GET/POST/PATCH endpoint execution through composition. `ApiIntegrationBase` exposes the ordinary HTTP adapter; `BrowserHttpExecutor` uses the existing authenticated Electron transport. Endpoint definitions own native-hook metadata for both ordinary and streaming calls. Bounded SSE/NDJSON events are delivered incrementally to C#; headers-only GET avoids buffering conversation bodies. Provider-owned authorization and signed transfer boundaries remain in Electron. Mutations dispatch once; uncertain submissions are not replayed.
- `BrowserAccountIntegrationBase` owns authorized account operations and local-history restoration through the shared integration recovery entry point. `HttpAccountIntegrationBase<TEndpoints>` adds typed model discovery, optional account-marker catalog caching, endpoint-driven submission, and stream-first completion and endpoint-selected reconciliation (single read or polling). Turn definitions are operation-local. ChatGPT defines protocol mappings, native preparation arguments, projects, files, exact-turn correlation and served-model interpretation in C#. Native Grok operations use the same account session base without the HTTP sequence. Gemini Account uses the same account base and a candidate native page-operation implementation. Authenticated provider verification is pending. Only the default model is exposed; attachments and implicit local-history restoration are disabled. Conversation ownership is retained in the current browser host only; after host restart or uncertain submission, continuation fails closed until safe durable ownership can be established.
- ChatGPT Account uses stream-first completion for eligible turns and one exact-turn conversation read for reconciliation or project verification. An explicitly rejected continuation can restore local history in a new conversation; uncertain submissions are never replayed. The shared model catalog cache is scoped to the authorized account.

This file records observed implementation behavior, not independent review or final release approval.
