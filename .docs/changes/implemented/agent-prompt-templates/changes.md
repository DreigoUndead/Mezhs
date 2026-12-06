# Changes

### 2026-12-04 — Plan

Execution: exec_59f23e9c817b411898a5590381669fff

- Completed: Read MEŽS and Gotham entry instructions, planning procedures, Agent architecture, current runtime specification, relevant testing routine, and historical instruction configuration change. Inspected AgentPromptBuilder, agent.yaml, instructions.yaml, AgentOptions, PolicyModels and PolicyDecoder. Classified as new change.
- Changed: Created agent-prompt-templates from main revision 75e24d2aa878ad77037d844db921c52a7499c18a. Recorded specification.
- Agreed: Move model-facing prose out of the builder; retain policy enforcement in code. Owner authorized starting workflow, not implementation or merge.
- Findings: Completion guidance is currently appended conditionally to every RequireDone continuation and command result. Moving it only to development would affect custom policies. PolicyDecoder separately emits hardcoded protocol instructions. Design must address compatibility and identify any additional scope for owner approval.
- Findings: GitHub inspection covers committed main only; local overrides and environment-specific workflow files are not verified. The documented Gotham environments/mezhs.md URL returned 404.

### 2026-12-04 - Design

Execution: exec_77f57b7511b2474b92115aa91e254068 (continued Design after execution retry)

- Completed: Inspected builder, configuration loader, recursive validation, policy decoder, registry, recovery path, existing test fixtures and relevant Gotham procedures. Robin assessment: fixed prose in builder establishes the configuration problem; proposed change addresses it through existing configuration responsibilities.
- Changed: Added design.md with structural inventory, flow and verification. No production changes.
- Findings: Normal overrides inherit new fields; explicit standalone configurations require migration. Recommend owner approval of migration before Development. Stored snapshots are evidence; recovery resolves current registry settings, not the snapshot. Preserve existing behavior; immutable restoration is separate. PolicyDecoder protocol prose is outside scope. Independent PlanReview is next.

### 2026-12-04 - PlanReview

Execution: exec_14d5d5c787e8436388f1d37019ba135b

- Completed: Independent specification and source review, Batman and Catwoman checks. No structural changes required. Codegraph regeneration is expected.
- Agreed: Owner selected A. Existing standalone configurations require migration of five message keys. No fallback mechanism.
- Findings: PolicyDecoder prompt generation and restart recovery semantics remain outside scope. Development approval pending.

### 2026-12-04 - Design revision

Execution: exec_08652eb4077e4729beab08db0fec4cd4

- Completed: Joker, Robin and Catwoman checks; inspected Core and Agent configuration loaders, policy compilation, runtime consumers and test fixtures.
- Changed: Replace previous prompt-only design with shared YAML-backed configuration hierarchy per owner direction. Preserve existing class names where possible to avoid consumer churn.
- Agreed: One root class per file, common base with GetValue and constructor Refresh, nested configuration classes over memory.
- Findings: Proposed removal of unreachable missing-error fallback requires approval with revised design. Other prompt producers remain outside scope. No live reload proposed. Existing restart recovery behavior retained. Independent PlanReview required before Development.

### 2026-12-04 - PlanReview

Execution: exec_778af5bd2d094ff285b40a4f21faa2d2

- Completed: Independently reviewed revised specification and design against Core and Agent configuration loaders, policy compilation, prompt composition, startup, consumers and test references. Executed Batman and Catwoman checks.
- Changed: Corrected cross-assembly ServerOptions constructor accessibility. Specified detached mapping and effective policy construction methods, validation after message override merging, immutable exposed policy collections, snapshot field boundaries and targeted regression checks. Clarified existing instruction sidecar root tolerance. No substantial logical design change.
- Findings: Existing sequential prompt replacement can replace tokens introduced by earlier replacements; the specified nonrecursive behavior requires a regression test. The rejected-completion null-error fallback is unreachable on the inspected runtime path. Removing it remains subject to revised design approval. Production implementation, automated verification and live verification have not started.
- Agreed: Preserve prior standalone configuration migration decision and existing recovery semantics. Owner approval of the revised design is pending.

### 2026-12-04 - Design revision

Execution: exec_2372d4a2230846e88653ecb4cd96c784

- Completed: Reviewed configuration consumers, service composition and existing regression tests. Executed Robin assessment.
- Agreed: Owner selected static configuration roots with ordinary connection and policy classes and a shared container accepting YAML content instead of filenames.
- Changed: Replaced inheritance-based design with composition. Retained shared filesystem loader. Specified immutable in-memory sections, candidate validation before publication, and explicit service constructor dependencies. Updated specification, structural inventory and verification requirements.
- Findings: Static roots increase the affected file count from 18 to 25 production files. Actual code reduction remains unmeasured. Concurrent reinitialization is outside scope. Detailed design and completion-error fallback removal require owner approval after independent PlanReview. No production changes.

### 2026-12-04 - PlanReview

Execution: exec_a410934e5e414b70bb2b557165d67e6f

- Completed: Independent review of static configuration design against source and specification; Batman and Catwoman checks completed.
- Changed: Clarified root publication, policy ID comparison, instruction-sidecar validation and immutable access guarantees. No substantial logical design changes.
- Agreed: Owner explicitly approved the revised design and authorized Development, including four new YAML message keys and removal of the missing-error fallback.
- Findings: Code reduction remains unmeasured. Production implementation and verification have not started.

### 2026-12-04 - Development

Execution: exec_ce0ecdb5eed84336a08c5fd651e54e38

- Completed: Implemented the approved static configuration roots, shared immutable YAML container, explicit service dependencies, unified policy hierarchy and four prompt templates. Performed Joker checks and corrected findings.
- Completed: Release solution build, Core and Agent architecture, browser limits, policy decoder, attachment staging, store migration, cancellation recovery, Core API and Agent API tests passed. Configuration and prompt regression probes passed. Agent protocol result test passed in execution 13540 after correcting Windows PowerShell fixture decoding with a UTF-8 BOM.
- Changed: Production diff is 642 additions and 688 deletions, net reduction 46 lines. Updated affected architecture and specification documents.
- Findings: Additional diagnostics API test has a pre-existing assertion mismatch: baseline Agent host supplies deleteChats to MapMezhsApi, but the assertion requires a parameterless call. Left outside scope. Release build reports existing WhatsApp warning and npm audit warnings.
- Findings: The configurable initial message can omit or change the execution envelope used by AgentWorker result aggregation and Agent Web message grouping. Default templates pass, but arbitrary overrides can silently break these functions. Recommend retaining the envelope in code and configuring only model-facing text. This changes the approved template contract and requires owner decision before proceeding.
- Pending: Owner decision on envelope handling, remaining verification and independent live Testing and CodeReview. Do not finalize or merge.

### 2026-12-04 - Development correction

Execution: exec_ca1797362e3841159f7b97d0f5aa94a4

- Agreed: Owner approved keeping the execution envelope in code. Configuration controls prompt text, not MEŽS runtime behavior.
- Changed: Restored the fixed envelope in BuildInitial. Removed it and its executionId placeholder from the YAML template contract. Updated design, runtime specification and regression assertions.
- Completed: Policy decoder, Agent protocol result and Agent Release build passed in execution 13572. Build reported zero warnings and errors. Custom initial templates retain the fixed envelope.
- Pending: Independent live Testing and CodeReview. The unrelated baseline diagnostics assertion failure remains recorded above.

### 2026-12-04 - Testing

Execution: exec_2f2c28eece0a45e18137bb022d700d52; owner decision: exec_aca9270bb92943fe8be356d606d46305

- Completed: Isolated live testing at 91419802c583b7a93e62bfd6794f3870696ff951. Startup, policy compilation and snapshot, custom initial template, fixed execution envelope, Gemini message delivery and completion guidance verified. Evidence: 13593, 13596, 13598, 13601, 13603. Isolated processes and temporary storage removed; owner API health verified.
- Findings: ChatGPT guest login required (13594). Gemini replies did not contain executable command delimiters in stored content; model omission versus extraction behavior remains unresolved. Live shell execution and command-result continuation were not verified. No regression attributable to the candidate was established.
- Agreed: Owner explicitly waived remaining live Testing after reviewing residual risk. Testing is partially verified with an accepted waiver, not an unconditional PASS. Proceed to independent CodeReview.
- Changed: Task record only; no production changes during Testing.

### 2026-12-05 - CodeReview

Execution: exec_69b03eddc0b542b2932e2f1599dd9fd1

- Completed: Independent implementation review using connected GitHub tools. Batman, Catwoman and Joker checks completed against the approved design.
- Findings: Windows drive-relative and root-relative path resolution changed. Confirmed by .NET 10 comparison (13618) and failing regression test (13619).
- Changed: Restored original path resolution semantics in YamlConfig.ResolvePath and added regression coverage. No structural design change.
- Completed: Browser configuration and policy decoder tests PASS (13620). Release solution build and Core and Agent architecture tests PASS (13621).
- Findings: Existing compiler and npm warnings remain. Prior live testing waiver and unrelated diagnostics failure remain applicable. Automated verification establishes restoration of original path behavior.
- Pending: Owner approval before Finalization.


### 2026-12-05 — Owner rejection: simplify configuration access

Execution: exec_fd385fbf4272491289091e72119f6993

- Rejected: Previous owner approval was withdrawn. The owner rejected the AgentOptions validation pass and requested nullable typed access, conversion exceptions, property-level defaults, get-only properties and regression checks for overrides.
- Changed: Removed AgentOptions.Validate. Kept closed-key and policy-reference checks at initialization. Moved the Agent API loopback check to host composition. Removed redundant explicit-null checks from Core connection limits and policy completion/timeout settings. Moved defaults into get-only properties and removed explicit backing fields from policy settings. Configuration scalar conversions now use Convert.ChangeType.
- Changed: Updated Core and Agent override regression coverage for explicit null defaults and invalid scalar conversion. Updated the architecture and design records.
- Pending: Release build, focused automated verification, independent review of the correction and owner approval before Finalization.


### 2026-12-05 — Remove the parallel Core validation pass

- Changed: Removed `MezhsOptions.Validate` as well. Core initialization now checks closed mapping keys and materializes typed connection sections before publishing the candidate. Scalar conversion remains in `Configuration.GetValue<T>`; defaults remain in the property declarations.
- Preserved: Invalid connection values still fail before the new Core configuration is published. Connection identity and limits constraints remain in `ConnectionOptions`; duplicate connection IDs fail naturally when `IntegrationRegistry` builds its dictionary.
- Changed: Updated the design and architecture test to prevent either root-level Validate pass from returning.

### 2026-12-05 — CodeReview — Owner correction

Execution: exec_c816aaf472474163adc2fd54d557c8ad

- Completed: Release build (13678), browser configuration (13680), policy and override regression tests (13681), Core architecture (13684) and Agent architecture (13685) passed at 49a82da1. Existing compiler and npm warnings remain.
- Changed: Implemented virtual get-only instance configuration properties with defaults in property declarations. Kept eager typed instance construction and removed repeated Core scalar reads during initialization. Closed-key checks return the same configuration to support property initialization.
- Preserved: Required templates must be nonblank. Connection limit and policy timeout constraints remain in their owning typed settings.
- Changed: Added a reflection test for the requested property contract and a blank-template override regression test.
- Pending: Repeat affected verification and independent review before owner approval. Prior partial live verification and accepted waiver remain recorded above; assess whether the correction invalidates that evidence.

### 2026-12-05 — CodeReview — Automated verification

Execution: exec_c87587e28e7f45ca959ac632e7a8cd16

- Completed: Release solution build at 70ff45cf passed with zero errors. Existing WhatsApp CS0114 and npm dependency warnings remain.
- Completed: Browser configuration (13706), policy decoder with virtual property reflection and synthetic override regression tests (13707), Core and Agent architecture checks (13709) passed at 70ff45cf.
- Limitations: Personal deployment override files were not exercised. Earlier live verification and owner waiver apply to the earlier candidate; review must assess the changes to startup acceptance and whether further live verification is required. No merge or finalization.
- Pending: Independent CodeReview of the owner corrections, including removed semantic startup checks and the remaining configuration initialization responsibilities, followed by owner approval.


### 2026-12-05 — 7 — CodeReview

Execution: exec_9edf5cc6084b4aa1ad4035698794ab52

- Owner approved removal of unused configuration version and transport.type keys.
- Owner approved ushort idleMinutes, empty Core connection collections and duplicate display names. Unique IDs remain enforced by the registry.
- Owner approved DirectoryInfo workspace creation on access and caller-member-name configuration access. Explicit YAML paths remain case-sensitive.
- Owner approved removal of mandatory Agent API loopback binding and its rejection test. Keep the loopback default and other security controls. Deployment controls network access.
- Updated configuration fixtures, tests, specification, design and security documentation. Personal overrides with removed keys require migration.
- Release builds passed (13807, 13809); configuration, policy and architecture tests passed (13808); HTTP smoke passed (13813). No remote listener or real-provider run performed. Earlier provider waiver remains limited to its recorded scope.

### 2026-12-05 — CodeReview — Owner rejection and decision

Execution: exec_2bbda9da640441288c0e143322d6d677

- Owner rejected CodeReview #8 and requested a deeper review of hardcoded keys, validation, nullable types, configuration dependencies, singleton composition, enums and code size.
- Owner approved ignoring unused YAML keys. Remove explicit key lists and ValidateKeys. Do not add reflection-based schema validation in this task.
- Retain consumed-value validation and policy enforcement until separately reviewed. Update affected tests and documentation; retain exact snapshot field-set checks in tests.
- Pending: automated verification and resolution of remaining owner feedback before approval.

### 2026-12-05 — CodeReview — Configuration access decisions

Execution: exec_8a5465838d4b481ca871f97910c01b71

- Owner confirmed that Core options belong to Mezhs.Api and Agent options to Mezhs.Agent.Api. Preserve project separation. Do not relocate the configuration roots or refactor the browser architecture in this task. Supply the isolated browser library with its required parameters or configuration object.
- Owner approved validation at property access rather than separate eager validation passes. Use appropriate nullable and unsigned types and property defaults. Validate additional semantic constraints at the property or consuming boundary.
- Owner approved treating missing configuration sections as empty mappings where properties provide defaults. Required individual values fail on access.
- Pending: command enum design, remaining simplifications and automated verification. These decisions are recorded before implementation.

### 2026-12-05 — CodeReview — Command identity decision

Execution: exec_c94862f5e83441e1883e56b05e1065b7

- Owner approved keeping the existing command registry, CommandBehavior and PolicyActionRuleDecision enums and YAML policy structure. Do not introduce a command-name enum or a second source of truth. Simplify normalization while retaining registry-based validation and policy enforcement.

### 2026-12-05 — CodeReview — Initialization contract

Execution: exec_710c3a1e9d404951b2b930dad5356599

- Owner approved removing defensive initialization accessors. Use direct static configuration and source properties initialized explicitly before startup. Access before initialization is a programming error.

### 2026-12-05 — CodeReview — Property names and implementation

Execution: exec_07271446db9c4274834101f1d0fd27fc

- Owner approved deriving YAML keys from property names where they match. Use explicit keys for external protocol names and structurally different paths only.
- Applied approved corrections: roots load YAML without semantic validation, typed getters validate on access, optional sections default to empty mappings, nullable/unsigned conversion replaces custom numeric validation, command registry remains authoritative. Removed eager cross-configuration reference validation.
- Kept browser project and lifecycle unchanged. IntegrationHost receives required values and is constructed by the registry factory rather than registered separately.
- Updated design, specifications and regression fixtures. Automated verification and independent review remain pending. No finalization.

### 2026-12-05 — CodeReview — Correction verification

- Implementation d2f44410 and architecture probe correction 9fc1c494 are committed on the task branch. Isolated detached worktree: D:\Projects\Mezhs-config-simplification-07271446.
- Agent API Release build passed (13973, zero warnings/errors). Browser limits, policy decoder (including snapshot, prompt and timeout assertions), and Core architecture passed (13974). Agent architecture initially failed because it expected auto-property initializers rather than approved access-time getters. Updated that assertion; repeat passed (13975).
- Core HTTP smoke passed (13977). Agent smoke initially could not start the unbuilt Agent Web executable. Built Agent Web Release successfully and repeated Agent HTTP smoke (13978): PASS, including Agent Web loopback and browser CORS restrictions. npm reported 1 moderate and 2 high vulnerabilities and an install-script warning; no dependency changes were made.
- Production diff against the previous review candidate 60a4dccc: 121 additions, 170 deletions, net -49. Against task base 75e24d2a: 495 additions, 692 deletions, net -197 (1.40 deletions per added line). Excludes tests, docs and generated graph.
- No new authenticated provider delivery test, remote binding test, or personal deployment override test. Earlier waiver is not new live evidence. Automated tests cover configuration conversion, effective policy behavior and mock HTTP execution; independent reviewer must determine whether remaining live verification is necessary.
- Independent CodeReview #10 must challenge the implementation and documentation against the owner decisions, including complexity, property-key derivation, immutable snapshots, nullable/default behavior, unsigned ranges (timeout 1–65535 seconds, browser limits retain int range), registry validation and service composition. No merge or release without owner approval.

### 2026-12-05 - 10 - CodeReview

Execution: exec_3e6c62e22be84f8ba1756182c15bf091

- Completed: Independent Batman, Catwoman and Joker review at 524361ae. Reviewed configuration getters, command normalization, policy compilation and snapshots, prompt composition, service dependencies, owner decisions and documentation.
- Findings: Null connection collections failed while missing and empty collections succeeded. Instruction sidecar value errors lost file context when validation moved to access-time. Both reproduced in isolated probe 14003.
- Changed: Treat null connection collections as empty and preserve instruction file diagnostics at access-time without restoring eager validation. Added focused regression tests.
- Completed: Agent Release build, browser configuration and policy decoder passed after corrections (14006); Core and Agent architecture passed (14007). Initial independent policy test needed restore and Release build prerequisites (13997-13999); initial ad hoc probe had a source-generation error (14002), corrected in 14003.
- Findings: Optional empty policy mappings and unknown-key tolerance follow the approved design. Existing registry-based command validation, immutable effective policy data and unsigned conversion boundaries are retained. The small duplicated string normalization helper does not justify another abstraction.
- Limitations: No new authenticated provider, remote binding or personal deployment override verification. Corrections concern configuration access and error reporting, covered by deterministic tests; no new provider scenario is required for these corrections. Previous partial live verification and owner waiver remain limited to their recorded scope.
- Pending: Independent review of the two corrections and owner approval before finalization. No merge or release.

### 2026-12-05 - 11 - CodeReview

Execution: exec_8da21781d9eb484c9bd6b841a29c50aa; owner approval: exec_79eb9677cb3e4161ac2af85718cf269b

- Independent review of 9b618a73 confirmed null connection collection defaults and access-time instruction file diagnostics.
- Agent Release build passed (14021). Browser configuration and policy decoder passed (14022). Core and Agent architecture passed (14025).
- No further functional or architectural findings in the correction scope. No production changes. Two earlier test whitespace lines remain; the latest commit passes the whitespace check (14026).
- No new authenticated provider, remote binding or personal deployment override verification. Prior partial live evidence and owner waiver retain their recorded scope.
- Owner approved CodeReview #11 and authorized Finalize.

### 2026-12-06 - Finalize preparation

- Owner approval recorded at fbbdbf6b. Archived task records. The merge preview against main 386f0af3 found only a generated Codegraph conflict; regenerate on integrated source. Agent command grammar and rich UI are unchanged. Corrected the obsolete handoff reference.
- Use a MINOR release because explicit standalone Agent configurations require four new templates and the Agent listener acceptance contract changes. Preserve all recorded testing limitations.

- Integrated candidate: regenerated Codegraph (14065), Agent API Release build PASS (14066), browser configuration, policy decoder and Core/Agent architecture PASS (14067). No production conflict resolution was necessary. Release version 0.12.0.
