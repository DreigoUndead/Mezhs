# Gemini browser account integration

## What
Add an authenticated Gemini browser account integration to MEŽS, distinct from the existing Gemini guest integration. Reuse existing browser account infrastructure wherever it fits. Minimize new provider-specific code, particularly JavaScript.

## Why
Allow conversations through an authenticated Gemini browser session while retaining shared MEŽS chat, model, cancellation, lifecycle and recovery behavior. Avoid duplicating infrastructure or introducing speculative abstractions.

## Where
- integrations/Mezhs.Integrations.Gemini: existing guest integration and its browser module; account implementation belongs here.
- src/Mezhs.Integration.Browser: BrowserIntegrationBase, BrowserAccountIntegrationBase, BrowserAccountSession, HttpAccountIntegrationBase, BrowserHttpExecutor and browser endpoint contracts.
- src/Mezhs.Integration.Abstractions: integration contracts and typed HTTP client.
- electron/: authenticated Chromium context, browser operation routing and transport.
- mezhs.yaml and relevant registration/configuration paths: expose a separate Gemini account connection.
- Existing ChatGPT account and Grok account providers: working examples, not protocols to copy indiscriminately.

## Documentation
- .gotham/docs/architecture/IntegrationRuntime.md
- .gotham/docs/architecture/ArchitecturePrinciples.md
- .gotham/docs/architecture/SecurityBoundaries.md
- .gotham/docs/routine/Credentials.md
- .gotham/docs/routine/IsolatedInstance.md
- .gotham/docs/routine/Testing.md
- .gotham/docs/changes/implemented/endpoint-driven-account-integrations/plan.md

## Requirements
- Preserve gemini-web guest behavior and introduce an independently configurable authenticated account integration.
- Challenge the current framework against real Gemini requirements before extending it. Reuse BrowserAccountIntegrationBase and account session ownership; prefer typed HttpAccountIntegrationBase and C# protocol mapping only if verified provider operations support them. Otherwise use the narrowest necessary existing browser operations.
- Keep browser-specific JavaScript to the indispensable page, authentication, native security and transport interactions; use C# and existing helpers for general orchestration. Avoid a new generic framework without demonstrated need.
- Establish actual authenticated Gemini send, response completion, conversation continuation, model discovery and optional feature behavior from evidence. Do not invent undocumented endpoint contracts or rely on unverified assumptions.
- Preserve distinct chat contexts and account identity, secure credential boundaries, bounded responses, cancellation and best-effort stop, provider session lifecycle and Core-owned persistence.
- Never replay a possibly submitted prompt automatically. Preserve exact-turn response association and report uncertainty rather than fabricating successful completion.
- Support model selection, files and other provider capabilities only where actual Gemini behavior is established; accurately report unsupported or unverified features.
- Keep owner browser sessions and application data untouched. Use isolated runtime tests and request interactive login only when required. Never log credentials, cookies or secret tokens.
- Add focused regression and provider-specific tests, record build and verification evidence, and retain Gotham review and owner approval gates.
- Measure provider-specific production code and JavaScript changes; prefer deletion or reuse over relocation and unnecessary new layers.

## Risks
- Gemini private web protocols, DOM and browser-native security mechanisms are subject to change.
- Authenticated sessions might not be available for live verification; a working local browser profile cannot be assumed from a ChatGPT credential export.
- Uncertain provider submission or response streaming can cause duplicates or incorrect conversation state if recovery is careless.
- Introducing account behavior must not regress Gemini guest, Grok or ChatGPT account operations.
- Model catalogs, attachments and conversation semantics may differ materially from existing providers; generic infrastructure may not apply to all operations.

## Acceptance criteria
- A separately selectable Gemini account connection can open a dedicated browser session and authenticate through the existing account lifecycle.
- With a valid authorized session, a new prompt returns the correct Gemini reply, and follow-up turns preserve the expected remote conversation where supported.
- Concurrent local chats remain isolated; cancellation and errors are bounded and do not silently replay a possibly submitted request.
- Model listing, selection and optional capabilities reflect verified Gemini behavior rather than assumptions.
- No duplicate generic transport, account ownership, polling or recovery framework is introduced; remaining provider JavaScript has an explicit necessity.
- Existing Gemini guest and other account integration behavior remains compatible according to relevant tests.
- Relevant Release build and automated tests pass, and live authenticated end-to-end testing is recorded as passed or explicitly blocked with evidence.
- Design, tests, scope, code-size evidence and outstanding limitations are documented before owner approval for integration.
