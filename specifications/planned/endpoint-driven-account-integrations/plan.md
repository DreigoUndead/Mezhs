# Endpoint-driven account integrations

ID: endpoint-driven-account-integrations
Branch: endpoint-driven-account-integrations
Level: High-risk
Base: 07981ddadfd60da99d5b47a58466b2b9f6bfb491

## What

Refactor ChatGPT account integration toward reusable account operations implemented by base classes, driven by provider endpoint declarations, mappings and necessary overrides. Use a prospective Gemini account integration as the design counterexample and existing Grok account integration as a concrete compatibility case. Do not implement Gemini account functionality or redesign guest integrations. Preserve current behavior and security boundaries.

## Why

The previous typed HTTP refactoring generalized request transport, but the ChatGPT provider still owns substantial generic orchestration. The owner expects substantially more code removed than added, not relocation of complexity. Batman applies to each proposed abstraction.

## Acceptance criteria

- [ ] The account base owns reusable authorized operation and conversation lifecycle mechanics; provider code owns protocol meaning and real deviations.
- [ ] Existing typed endpoints are the default means of declaring ordinary HTTP operations. Endpoint configuration has one authoritative source; streaming and ordinary calls use consistent native-hook semantics.
- [ ] Extract or eliminate duplicated model normalization, session invocation, generic file metadata, polling and other demonstrated common mechanics where doing so simplifies the complete implementation.
- [ ] No ChatGPT-specific endpoints, response fields, model conventions, or obligatory preparation/polling/file protocol in shared classes. A hypothetical Gemini provider can complete a turn directly or use shared polling without changing shared code. Grok can retain its native implementation.
- [ ] Demonstrate a minimal representative second-provider implementation using test-only fixtures and existing Grok behavior, without speculative production Gemini endpoints or a new workflow engine.
- [ ] Substantial net production-code reduction across all affected provider and shared code. Target at least twice as many deleted as added production source lines in aggregate; if infeasible, report evidence and obtain owner agreement before accepting a weaker target. Report per-area and total additions, deletions and before/after physical LOC; exclude tests, generated artifacts and documentation from the ratio. Include moved code, do not game formatting or delete supported behavior.
- [ ] Preserve account identity and cache isolation, per-chat context ownership, authorization handling, admission, cancellation, safe restoration, continuation identity, served-model reporting, workspace validation, attachments, bounded transport and no replay after uncertain submission.

## How

Prefer ordinary virtual methods and existing typed contracts over new operation descriptor hierarchies. Keep one browser/session owner. Review actual callers before removing or changing hooks. Design shared operations around normalized integration inputs/results, not ChatGPT JSON. Distinguish generic sequencing from provider protocol sequencing.

Inventory to investigate: BrowserAccountIntegrationBase and BrowserIntegrationBase for authorized execution and default operations; IntegrationRuntimeModels and IntegrationHttpClient for existing contracts, redundant hooks and endpoint consistency; ChatGptIntegration and GrokIntegration for duplicate model and send wrappers; ChatGptTypedHttpEndpoints, ChatGptAccountProtocol, ChatGptConversationState and ChatGptAccountFiles for endpoint consolidation and extraction/removal of generic mechanics. Consider BrowserHttpExecutor and shared Electron modules only where demonstrated duplication can be eliminated without weakening trust boundaries. No broad changes to Core storage, public API or guest behavior.

Model discovery should allow typed endpoint mapping directly to IntegrationModel values, or a native override, with shared normalization. Preserve existing ChatGPT catalog behavior: account-marker isolation, completed catalog reuse, explicit refresh, shared in-flight loads and independent waiter cancellation. Do not impose caching on providers that do not currently require it. Prefer passing model selection with the turn rather than requiring empty SetModelAsync overrides; preserve validation for providers that do not support selection.

Conversation orchestration should own context acquisition and common preparation/restoration, but not assume all providers use remote parent IDs or follow the same submit/read sequence. Use a narrow override for genuinely different provider execution. Recreate only after explicit pre-submission evidence; never infer safe replay from generic failure. Shared polling, where useful, consumes provider-defined observations rather than interpreting provider data. Preserve exact-turn correlation.

File mechanics should reuse existing IntegrationInputFile and BrowserHttpExecutor transfer facilities where practical; avoid introducing duplicate DTOs or transfer ownership. Provider limits, registration, processing and reference mapping remain provider concerns. Shared helpers must not make ChatGPT upload or download stages mandatory. Keep credentials and necessary native hooks browser-local; no changes to provider authorization/security mechanisms for purposes of code reduction.

Before production implementation, record a concise code-level design in this plan: affected files and methods, additions/removals, proposed signatures, justification of every new abstraction, expected LOC balance, and a Gemini thought experiment showing how an implementation would consume the same methods. Compare extraction against deletion/simplification and leaving genuinely provider-specific code alone. Any consequential departure from accepted requirements requires owner approval. Do not optimize line count by compressing readable code.

## Steps

1. **Plan Review** - Independently validate scope, design direction, reduction measurement, verification and compatibility. Correct material findings and repeat independently as required.
2. **Development** - Record the code-level design before editing production code. Implement the smallest coherent refactor, tests and documentation; measure reduction against the fixed base; run developer verification and commit/push. Stop for owner decision if the reduction target or behavior preservation cannot be achieved.
3. **Code Review** - Independently verify architecture, actual net reduction, endpoint ownership, Gemini extensibility, existing provider compatibility, security, correctness and regression tests. Correct findings and repeat when required.
4. **Testing** - Independently verify the changed revision in isolated runtime, including live ChatGPT account operations and relevant existing provider regressions. Follow repository credential/isolation rules. Record unavailable tests as BLOCKED unless explicitly waived by owner.
5. **Deploy** - Present verified changes and LOC evidence; obtain explicit merge approval before modifying main.

## Verification

Release solution build; integration contracts and typed HTTP probes; ChatGPT account protocol flow; conversation restoration; account login flow; integration resources, cancellation and browser admission checks; applicable architecture and Grok checks; relevant Node tests for HTTP streaming, signed transfer, account API, conversation unavailable, runtime discovery, packaging, guest and Grok compatibility. Run existing test conventions and record exact commands and outcomes. Add focused tests for changed shared behavior and a test-only second account provider; preserve existing contract coverage rather than replacing it with shallow tests.

Live isolated ChatGPT tests: model discovery, new and continued turns, selected model/effort reporting, workspace selection, input/output attachments, overlapping chats, cancellation and restoration with known unavailable conversation where feasible. Exercise existing Grok behavior for changed shared operations, including real delivery where live access is available. Distinguish baseline provider availability failures from introduced regressions; do not waive mandatory checks without owner approval. No live Gemini account test required because it is not being implemented.

## Changes

### 2026-12-01 - Initial direction

**Authority:** Owner approved proceeding with the endpoint-driven refactor and requested Batman, substantially more deleted than added code, and maximum reusable code when considering Gemini account integration. The 2:1 reduction target is the Planner's operational interpretation, subject to evidence and owner review if infeasible. Separate task worktree selected to avoid disturbing active main checkout.

### 2026-12-01 - Independent Plan Review (Step 1, PASS)

**Review:** Inspected the fixed base, current integration specification, browser/account session ownership, typed HTTP contracts, provider implementations, Codegraph model-selection results and existing verification harnesses. No unresolved blocking plan findings. The account session already supplies context ownership and authorization; do not duplicate it. Browser HTTP already accepts provider-owned origin, path and native-hook policy. Ordinary and streaming calls currently differ in how they pass native hooks, supporting the planned consolidation. Grok and ChatGPT demonstrate duplicated model normalization and account invocation, but most ChatGPT conversation-state and file-protocol code is provider-specific.

**Clarification:** Existing account-login-flow coverage requires completed catalog reuse, explicit refresh, account switching and independent cancellation of shared-load waiters. The cache wording now explicitly preserves those existing behaviors; no requirement or verification obligation is changed. Existing tests also distinguish native model IDs with identical display names, exact outgoing turn identity, pre-submission restoration and uncertain-submission failures. Preserve these assertions when adapting tests to the new architecture. The typed HTTP probe uses the existing diagnostic refresh path; preserve its verification purpose.

**Feasibility:** The five ChatGPT C# files total 1,348 physical lines, Grok integration 60 lines, and the existing account base 30 lines at this revision. A 2:1 deletion/addition ratio has not been demonstrated; moving code alone cannot achieve it. The existing pre-implementation design and owner escalation requirements remain essential. No production changes or live tests were performed in this review.

**Authority:** Independent Plan Reviewer; clarification of existing acceptance criteria and tests only. No material correction requiring another independent Plan Review. Proceed to Step 2.
