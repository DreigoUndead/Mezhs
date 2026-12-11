# Cite UI support

## What
Resolve supported Cite references to source links when the message contains matching provider source data. Show an unavailable-source indicator for references that cannot be resolved.

## Why
The shared renderer currently shows an unavailable-source indicator for every Cite element, even when the provider can supply source data. Users need access to the actual sources in Web and Agent Web.

## Where
- Provider-specific source production is outside this task. Do not modify ChatGPT or other integration implementations. Use representative native source fixtures to verify the shared functionality.
- The integration result, Core message storage and message projection must carry the necessary message-scoped data.
- The existing API message contracts and Web hosts must forward optional native message data.
- The shared Cite TSX component must resolve references and render links.
- See .gotham/docs/architecture/web.md, .gotham/docs/reference/supported-rich-ui.md, .gotham/docs/routine/testing.md, and .gotham/docs/changes/implemented/rich-model-ui-rendering/plan.md.

## Requirements
- Keep the Cite contract provider-independent. Do not put Cite-specific logic in provider integrations. Providers may optionally supply native source evidence in a separate task.
- Use the existing SQL StoredMessage record as the only persistent source of truth for original message text and optional bounded relevant provider data. Use generic optional JSON Data. Forward the data without provider-specific interpretation in Core. Do not persist resolved presentation parameters.
- Accept optional message-scoped native search_result_groups evidence without normalizing its records. The producer is responsible for supplying bounded evidence associated with the selected reply and its current-turn tool ancestors only. Producer implementation is outside this task. Verify message isolation using fixtures.
- Resolve literal ref and refs in the existing Cite TSX component using the raw message data. Match exact IDs. Preserve reference order and duplicates. Resolve valid references independently. Show an unavailable slot for each missing, malformed, conflicting or unsafe reference. Do not infer sources or use model-authored destination parameters as source evidence.
- Keep the presentation registration model: one registration and one TSX component. Forward opaque message data separately from model-authored attributes. Do not add a generic parameter handler.
- Do not add a separate store, HTTP capture, additional provider requests, a new parser architecture, a separate frontend resolver abstraction, persisted presentation overrides or provider-specific UI.
- Do not change request submission, reply selection or recovery behavior. Preserve existing native citation behavior and all rich UI security and command containment rules.
- Do not require provider extraction, stream/recovery parity or live ChatGPT source links for this task. These are deferred until a provider supplies Data.
- Update the affected architecture and supported rich UI reference before finalization.

## Risks
- Provider source data can be absent, malformed, conflicting, too large or associated with a different turn.
- Existing providers may not supply Data. Their Cite elements must retain the unavailable fallback.
- Untrusted URLs and markup can cause unsafe navigation or injection if treated as trusted presentation data.
- Persistence and projection changes can affect existing messages and both Web hosts.
- Verify the existing message storage format and registry extension points in Design. Do not introduce a separate persistence contract or unapproved schema change.

## Acceptance criteria
- A message with matching native source fixture data renders working source links in both Web and Agent Web. The link destination and available title match the message data. Use the validated URL host when the source has no title.
- Single and multiple references, repeated IDs and mixed resolved/unavailable references preserve their order and multiplicity.
- Unknown IDs, unsafe URLs, conflicting records, malformed data and unrelated-turn evidence cannot create active citation links.
- After reload, Cite resolves the same citations from the stored message without a provider request or a separate store. Existing messages with no data still show safe unavailable indicators.
- Automated tests cover optional data transport, storage and projection, parser/security regressions and shared rendering. Live application tests use isolated fixture-backed messages to verify both hosts, navigation and reload. No provider-specific implementation or verification is required.
- Existing native citation markers, ordinary Markdown, rich UI and Agent command authority retain their behavior.

## Owner-approved parser simplification

- Remove per-tag attribute allowlists and literal-array registration. Keep generic bounded syntax checks and component-owned parameter semantics.
- Preserve strict Agent command parameter rejection and structural containment. Unknown presentation parameters cannot provide citation evidence.
