# Cite UI support

## What
Resolve supported Cite references to source links when the message contains matching provider source data. Show an unavailable-source indicator for references that cannot be resolved.

## Why
The shared renderer currently shows an unavailable-source indicator for every Cite element, even when the provider can supply source data. Users need access to the actual sources in Web and Agent Web.

## Where
- ChatGPT is the first source-data producer. The existing account conversation pipeline already reads source metadata for native citation markers.
- The integration result, Core message storage and message projection must carry the necessary message-scoped data.
- The shared C# rich UI registry and projection must resolve Cite parameters with a registered server-side handler.
- The shared Cite TSX component must render the resolved parameters.
- See .docs/architecture/web.md, .docs/reference/supported-rich-ui.md, .docs/routine/testing.md, and .docs/changes/implemented/rich-model-ui-rendering/plan.md.

## Requirements
- Keep the Cite contract provider-independent. Do not put Cite-specific logic in provider integrations. ChatGPT supplies native source evidence through the existing pipeline.
- Use the existing SQL StoredMessage record as the only persistent source of truth for original message text and optional bounded relevant provider data. Use generic optional JSON Data. Forward the data without provider-specific interpretation in Core. Do not persist resolved presentation parameters.
- Retain relevant native search_result_groups/entries evidence, including ref_id, URL and title. Use only evidence from the selected reply and its current-turn tool ancestors already available in the existing pipeline. Preserve native reference tuples without provider-side Cite interpretation. Do not use data from other turns, branches, conversations or messages.
- Resolve literal ref and refs through a registered server-side parameter handler during projection. Match exact IDs. Preserve reference order and duplicates. Resolve valid references independently. Show an unavailable slot for each missing, malformed, conflicting or unsafe reference. Do not infer sources or use model-authored destination parameters as source evidence.
- Keep the presentation registration model: one registration and one TSX component, with a registered server-side handler where necessary. TSX renders resolved parameters, not provider data.
- Do not add a separate store, HTTP capture, additional provider requests, a new parser architecture, a frontend resolver, persisted presentation overrides or provider-specific UI.
- Do not change request submission, reply selection or recovery behavior. Preserve existing native citation behavior and all rich UI security and command containment rules.
- Establish stream and recovery parity. If the existing pipeline cannot supply sufficient selected-turn evidence within these constraints, escalate before changing the approved requirements.
- Update the affected architecture and supported rich UI reference before finalization.

## Risks
- Provider source data can be absent, malformed, conflicting, too large or associated with a different turn.
- The stream path can differ from conversation recovery. Existing source handling does not establish parity for Cite elements.
- Untrusted URLs and markup can cause unsafe navigation or injection if treated as trusted presentation data.
- Persistence and projection changes can affect existing messages and both Web hosts.
- Verify the existing message storage format and registry extension points in Design. Do not introduce a separate persistence contract or unapproved schema change.

## Acceptance criteria
- A live ChatGPT reply with matching source evidence renders working source links in both Web and Agent Web. The link destination and available title match the selected-turn provider evidence. Use the validated URL host when the source has no title.
- Single and multiple references, repeated IDs and mixed resolved/unavailable references preserve their order and multiplicity.
- Unknown IDs, unsafe URLs, conflicting records, malformed data and unrelated-turn evidence cannot create active citation links.
- After reload, projection resolves the same citations from the stored message without a provider request or a separate store. Existing messages with no data still show safe unavailable indicators.
- Automated tests cover provider evidence extraction, storage and projection, stream/recovery parity, parser/security regressions and shared rendering. Live application tests verify actual source associations and navigation.
- Existing native citation markers, ordinary Markdown, rich UI and Agent command authority retain their behavior.
