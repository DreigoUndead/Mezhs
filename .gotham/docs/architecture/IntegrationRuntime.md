# Integrations architecture

## Browser connection parallelism

`BrowserIntegrationBase` owns admission for browser model sends. Each `connections[].limits` accepts `maxParallel` (default 1; 0 means unlimited local active sends) and `minInterval` (milliseconds; default 0). The limiter covers account and guest providers and measures monotonic time between local admissions, not remote acceptance. `MessageService` serializes sends within one ChatId. Separate Core/Agent processes do not share permits; use the Agent host for shared chat and Agent sends.

Admission emits transient blocked/admitted signals only for actual capacity or start-spacing delays. `MessageService` binds them to the exact user message ID, and `AgentWorker` associates the send with its root execution. Agent API overlays effective `Waiting` only during admission blocking; durable root status remains `Running`. Provider waiting, thinking and progress are message details. The association and admission flag clear after admission or send exit.

One Electron main process belongs to each browser connection. Account connections share an authenticated Chromium session with a separate BrowserWindow/renderer per ChatId. Guest turns use fresh ephemeral sessions and windows without carrying cookies or local storage forward. Operation IDs route status, progress and results.

`BrowserAccountSession` uses a short shared-host state lock and a separate account login gate. Only one interactive login starts for concurrent waiting chats; waiting sends can cancel, and closing login ends the attempt without replay. The gate does not serialize full turns.

Agent root executions retain their selected connection's browser context across model/shell/wait cycles without holding a send permit during shell work. Terminal execution releases retention best effort, preserving other owners' retention. Ordinary successful account windows remain warm for up to `transport.idleMinutes`, with at most eight idle contexts per connection and least-recently-used eviction. Active and Agent-retained contexts are excluded. Failed or cancelled contexts retire after their last active use. The final Agent owner releases its context. Zero idleMinutes disables ordinary context caching and host idle shutdown; otherwise the shared Electron host retains its idle shutdown behavior.

## Current runtime contracts

### Typed runtime contracts

The connection-scoped `IntegrationRegistry` constructs one `IntegrationBase` provider per configured connection. Core owns chats, local messages, persistence, history and remote continuation mappings. `MessageService` persists the integration-generated outgoing user ID **before** submission and passes immutable per-turn `ChatContext` and `PromptRequest` to `PromptWithRecoveryAsync`.

`ChatContext.GetHistoryAsync` queries Core-owned history across connections, with nullable limit/offset and oldest/newest ordering. Integrations must not open Core storage directly. Core retains remote conversation and parent IDs per local chat and connection, including legacy parent IDs; existing local IDs, chat links, files and history are preserved.

`PromptResult` returns the assistant ID, complete reply text, model, optional provider conversation/parent IDs, deep link, output files and optional JSON `Data`. The producer returns independent, bounded data for the selected reply, limited to relevant current-turn tool evidence without unrelated or sensitive provider metadata. Core treats it as opaque; providers may omit it.

The integration contract exposes direct model/login/diagnostic methods rather than capability-module wrappers. `AllowFiles` gates input attachments; output files need no capability flag. Providers return the executed model when available, otherwise the best-known current/selected model. A UI warning compares an explicit non-default requested model with the same-connection reply model through persisted reply parent IDs, without retry or automatic reselection. A selected-model fallback is not independent verification.

`BrowserAccountIntegrationBase` owns authenticated prompting, login, models, diagnostics, Agent retention and local-history restoration through the shared integration recovery entry point. Guest integrations never use the persistent account session. `ApiIntegrationBase` is lightweight and exposes an ordinary HTTP adapter; `LocalModelIntegrationBase` remains a placeholder.

### Cancellation and recovery

Browser integrations expose `StopAsync(chatId, messageId)` for the existing Electron operation. On prompt cancellation, transport requests one bounded provider stop before local cancellation and context retirement. Outcomes are `NotActive`, `Unsupported`, `Attempted` or `ProviderConfirmed`; confirmation requires observed acknowledgement. ChatGPT Account uses an AbortSignal on its signed POST/stream and state polling; ChatGPT Guest, Grok and Gemini attempt their per-window stop controls.

Scoped stop never creates an authenticated host, changes admission Waiting, or retires peer contexts or the shared Electron process. Cancellation is best effort; remote outcome may be unknown. Uncertain submissions are never automatically replayed.

### Typed HTTP and provider protocols

`IntegrationHttpClient` owns typed GET/POST/PATCH encoding, JSON and C# SSE/NDJSON interpretation, response-size limits and single-dispatch semantics. `ApiIntegrationBase` composes it with ordinary HttpClient; `BrowserHttpExecutor` uses `IChatBrowserTransport`. Endpoint definitions supply native-hook metadata for ordinary and streaming calls. Electron's `typedHttp` runs same-origin `/backend-api/` calls inside the authenticated session without duplicating cookies, authorization or session ownership.

Electron frames bounded SSE/NDJSON events and delivers them in order to C# while the request is active. An acknowledged bounded queue provides backpressure independently of best-effort progress snapshots. Invalid frames and delivery failures fail explicitly. Headers-only GET probes avoid buffering bodies when only status is needed. Signed binary transfer validates destination and headers, separates credentials, rejects redirects and bounds upload/download streaming.

`HttpAccountIntegrationBase<TEndpoints>` owns endpoint-defined account turns, typed model discovery, optional account-marker model catalog caching, stream completion and endpoint-selected reconciliation (single read or polling). Turn definitions are operation-local. ChatGPT Account uses typed HTTP and C# normalization for models/projects. C# owns preparation, submission mapping, stream interpretation, reply ancestry, citations, files and final conversation recovery. Provider JavaScript owns authenticated fetch, request-local native Sentinel/conduit preparation and required page security hooks.

ChatGPT completes eligible turns from the stream and makes one exact-turn conversation read for reconciliation or project verification. An explicitly rejected continuation can restore local history in a new conversation; uncertain submissions are never replayed. The model catalog cache is scoped to the authorized account. Model selection and effort are supplied per preparation and turn without mutating the account's last-used model preference. Earlier concurrent distinct-model verification used the preference PATCH; equivalent live verification without it remains pending in this record.

ChatGPT Guest, Gemini Guest and Grok Account retain their DOM/native operations. Grok shares the account session base. No Gemini account implementation is introduced here.

## Provider request history

Electron installs session-level Chromium HTTP observation before loading provider modules and observes new sessions as created, including renderer/main-process requests, authentication, signed transfers and page assets. Direct C# provider HTTP uses the Core-created observed HTTP handler. Core checks provider egress before fingerprinting referenced provider artifacts; the registry admits only assemblies matching those fingerprints.

Browser modules declare eligible route labels and renderer turn attribution, checked against their existing home origin. Direct HTTP endpoints can supply fixed route templates in local metadata. Other requests use generic labels.

Core stores sanitized metadata in `chats.sqlite`: one row per observed redirect hop, with conversation POST and response stream sharing a row. Chromium internal retries can share a request ID. HTTP status remains visible if body processing or provider validation fails. Verified turns use their existing message ID; other requests use the capture epoch's connection reference. Prompts, replies, credentials, headers, query strings and raw bodies are excluded.

The history stream is independent of invoke polling. A bounded Core writer processes observations off dispatch and Electron control paths. A temporary capture start marker survives Core exit while SQLite is locked, is removed after epoch insertion, and stale markers are reconciled on restart. Core persists committed sequence and marks incomplete intervals for lost updates or unconfirmed final sequence. Missing evidence does not prove a request was never sent. See [Agent Web entry point](AgentToolsAndCommandProtocol.md#request-history).

This file records documented implementation behavior, not independent review or final release approval.
