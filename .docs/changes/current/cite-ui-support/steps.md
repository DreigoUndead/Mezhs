# Steps

### #1 — Plan

Execution: exec_dec543a2c5874375a849f8f02bb0701b
Continuation: exec_231185c47d004083b942378626e2cec8

- Established the clean branch baseline at 386f0af3 (v0.11.5).
- Confirmed that Cite already has an inert renderer and that the ChatGPT account pipeline handles native citation markers.
- Read the relevant architecture, rich UI reference, verification routine and related implemented plan.
- Reused the owner's prior Cite requirements. No new owner decision was necessary for scope.
- Created specification.md. No production code changed.
- Initial tool selection used shell for remote reads. Corrected tool selection and used the connected GitHub tools for repository operations.
- Design must establish actual storage and projection extension points and selected-turn stream/recovery parity. Prior design and test approvals do not apply to this new baseline.

### #2 — Design

Execution: exec_4af66828fe214fcebcd5252817382b39

Inspected the ChatGPT provider flow, Core message storage and projection, the registered rich-UI parser, the Cite component, tests and architecture documentation. Used the semantic CodeGraph to confirm the affected call paths.

Created a code-level design for bounded selected-turn source evidence. The design uses optional generic JSON data on PromptResult and StoredMessage, the existing SQLite JSON row, a registered server-side Cite parameter handler and the existing Cite TSX component. It does not add a provider request, a new store or a second parser.

The stream and recovery paths share CreateReply. Both will use one source-data extractor. Live testing must still confirm that the complete stream contains the required source evidence. If it does not, escalate before changing the approved requirements. No production code changed.

### #3 — PlanReview

Execution: exec_dfa849f1eb4348e29505f09708c432a6

Corrected specification and design after owner clarification. Independent PlanReview is required because the evidence scope changed. No production code changed. Live verification remains pending.

### #5 — PlanReview

Execution: exec_e6e15e5d8d7c4a7aa63c2951ae0630f5
Owner decision: exec_20a35330a657412e99c776a2031c1993

Independent review passed. Owner approved Development with all provider implementation changes and provider-specific verification removed. The shared design remains intact; fixture-backed verification replaces live provider source extraction. No production code changed.

### #6 — Development

Execution: exec_2a9715c9ccf6404bab05adcfd9cc8ac7

- Implemented the approved shared-only Cite design.
- Added persistence, parser and frontend regression tests.
- Updated the Core, integration and supported rich UI documentation.
- Development reported Release build PASS, optional Data persistence PASS, rich UI parser 163/163 PASS and frontend rendering 52/52 PASS.
- Live Web and Agent Web fixture-backed tests, citation navigation and reload remain pending.
- No provider implementation was added. Existing local agent.yaml and instructions.yaml changes were preserved.
- Next role: Testing #7.
