# Changelog

This changelog records project releases. One explicitly approved release creates one release version. Task integrations into feature do not create releases. Earlier work is recorded in Git history.

## [0.17.0] - 2026-12-12

### Changed

- Upgrade the Gotham Console and project workflow to the Gotham 2.0 contract.
- Persist global outcome handlers across procedure returns; keep inline outcome precedence and guard recursive recovery.
- Accept startup variables and forward assigned globals in quoted handoff arguments. Capture successful Do results directly and suppress unchanged document output.
- Remove application-instance workflow orchestration. Keep MEŽS isolation scripts and project-specific execution and credential guidance.
- Return a nonzero process exit code for command-level Gotham exceptions.

### Verification and approval

- The owner authorized the workflow redesign, direct updates to both main branches and version updates. Added interpreter and command-binding regression scenarios; the Windows build and regression execution have not been independently verified in this environment.

### Known limitations

- Restart existing Gotham executions and rebuild the installed console before starting workflows using the new contract.
- Retain the MEŽS workspace cleanup override pending Windows verification of ignored file symbolic-link removal.
- An interrupted workflow can leave task-owned resources that require recovery; resource cleanup is not an interpreter-level finally operation.

## [0.16.0] - 2026-12-07

### Added

- Add **Request history** in Agent Web for a chat or connection. View timing, HTTP status, transport outcome, and sanitized provider validation details.
- Capture provider HTTP in Electron sessions and in the Core direct HTTP transport. Track redirect hops and report known capture gaps. Keep credentials and request and response bodies out of history.

### Verification and approval

- The candidate passed independent Code Review. The integrated release passed the Agent API and both Web builds, 154 Node tests, three Chromium checks, and the typed integration and isolated Electron-to-Core probes. The owner approved this minor release. See the [verification record](.gotham/docs/changes/implemented/integration-request-history/steps.md).

### Known limitations

- The owner approved release with signed-in ChatGPT first-turn and continuation verification outstanding. The isolated test used loopback traffic.

## [0.15.0] - 2026-12-07

### Added

- Add separate error and warning boxes to the shared chat interface. Errors start collapsed at their first line. Activity warnings show their full text.
- Add **Retry** beside replayable errors in Core Web. It sends a new request using the original prompt, connection, model, and attachments and preserves the original message in history.

### Verification and approval

- Independent live testing verified Core Retry and keyboard disclosure in both Web interfaces. Agent warning rendering was verified with a seeded activity event. Independent Code Review passed and the owner approved the implementation for release. See the [verification record](.gotham/docs/changes/implemented/chat-error-retry/steps.md).
- The integrated release passed both Web builds, the Core API build and smoke test, and 57 chat, model, and rich UI regression checks.

### Known limitations

- Core Web can use Agent API. Agent recovery considers the latest chat message, which can include a Core replay. Command re-execution in that mixed-host recovery scenario was outside the live verification.

## [0.14.0] - 2026-12-06

### Added
- Add a reusable endpoint-driven HTTP account integration base for typed model discovery, turn submission, stream completion and reconciliation.

### Changed
- Move ChatGPT account orchestration into shared endpoint execution while preserving provider-specific protocol mappings, signed file transfers and browser authorization.
- Prefer stream completion and use exact-turn conversation reads when reconciliation or project verification is necessary. Restore rejected continuations only on explicit provider rejection; do not replay uncertain submissions.
- Reuse shared account operations for Grok while retaining native browser interaction.

### Verification and approval
- Independent review and live Testing #9 completed; owner accepted the implementation and authorized finalization.
- Live ChatGPT new and continued turns, overlapping conversations, attachment byte equality, cancellation and subsequent delivery passed. Grok Fast and Default delivery passed.
- Reconciled production candidate bd219054 passed Release build, 149 Node tests, 52 rich UI tests and 14 PowerShell regression suites (14288-14291). Live tests were not repeated after synchronization.

### Known limitations
- Live stale-conversation restoration failed and the owner accepted this edge case. The historical intermittent native requirements lookup failure remains outside scope. A separate API response serialization race remains unresolved.
- Grok Build was not exercised live. Local cancellation and reported model identifiers do not independently establish remote interruption or underlying model execution.
- The original code reduction target was not achieved; the owner accepted the implementation. Image metadata simplification is a separate task.

## [0.13.0] - 2026-12-06

### Added
- Render message-scoped Cite source links in both Web hosts using optional native message data persisted with the original message. Preserve reference order, duplicates and unavailable indicators.

### Changed
- Remove per-tag attribute allowlists and literal-array registration. Parse bounded literal data generically and keep parameter semantics in the owning component or command handler.

### Verification and approval
- Owner approved CodeReview and the attribute simplification (exec_09c1b597e9f948a2846a3fbe75fe2438).
- Reconciled candidate: Release solution build with zero warnings and errors, ChatStore and Core/Agent projection passed (14225); RichUi 163/163 (14215); frontend and Chromium 72/72 (14224).
- Earlier independent live fixture verification of both Web hosts, navigation and reload passed on 15e84bc8 (14117, 14119).

### Known limitations
- Provider source extraction remains outside this release. Messages without matching native data display unavailable indicators. The earlier live fixture scenarios were not repeated on the reconciled candidate; automated parser and browser regressions were repeated.

## [0.12.0] - 2026-12-06

### Changed
- Consolidate Core, Agent and instruction configuration into shared YAML loading and typed configuration access. Remove redundant loaders and policy models.
- Configure four additional Agent prompt templates in YAML while retaining fixed execution metadata, command enforcement and detached effective policy snapshots.
- Ignore unused YAML keys, apply property defaults and validate consumed values on access. Preserve override merging and explicit configuration paths.
- Permit configured Agent API network listeners while retaining the loopback default and Agent Web restrictions. Deployment must restrict access to trusted callers.

### Verification and approval
- Independent CodeReview #11 passed; the owner approved finalization of fbbdbf6b.
- Integrated candidate: Agent API Release build passed with zero warnings and errors (14066); browser configuration, policy decoder, Core architecture and Agent architecture checks passed (14067). Codegraph regenerated with native parsing and zero fallback files (14065).
- Earlier candidate checks included Core and Agent HTTP smoke and partial isolated live Gemini verification.

### Known limitations
- Standalone Agent configurations must provide initial, policyInstructions, truncationNotice and completionGuidance templates.
- Remaining live command execution and continuation checks were waived by the owner after partial verification. No new authenticated provider, remote listener or personal deployment override verification was performed.
- The earlier unrelated diagnostics assertion failure remains outside this task.

## [0.11.5] - 2026-12-05

### Changed
- Report bounded lookup counts when ChatGPT's signed-in browser request preparation fails. The counts distinguish failed imports, missing caches, and unrecognized or ambiguous exports without recording credentials or response content.
- Discover ChatGPT runtime assets through Resource Timing and reuse the verified function within its renderer document.

### Verification and approval
- The owner approved merging the published diagnostic. Isolated signed-in tests on `4a695b98` completed a new turn and a follow-up with matching replies and request parents.
- The integrated candidate passed 144 Node tests, the typed C# ChatGPT protocol checks, and the Agent API Release build with zero warnings and errors.

### Known limitations
- The original lookup failure did not recur in the captured live test. The additional diagnostic is available to identify the failing step if it recurs.

## [0.11.4] - 2026-12-04

### Changed
- Onboard MEŽS to Gotham with project-specific workflow overrides and a release procedure.
- Consolidate project documentation by subsystem, separating architecture, current contracts, operational procedures and historical design material.
- Migrate existing task records without changing their content; preserve testing isolation, credential safeguards and Codegraph automation.
- Correct the integration streaming documentation and update affected references.
- No application runtime behavior changed.

### Verification and approval
- Owner approved the migration and merge. PR [#77](https://github.com/DreigoUndead/Mezhs/pull/77) merged as `973ca7efaaa171bf9151d3913760d4df3a3031c3`.
- Verified all 35 migrated task files retain their original blob hashes and all 83 manifesto sections were assigned to subsystem documents.
- Checked relative Markdown link targets across 71 active and historical documents; corrected two stale architecture references.

### Known limitations
- No live application testing or independent full source audit was performed for this documentation-only change.
- Release tag creation requires a supported Git operation.

## [0.11.3] - 2026-12-02

### Changed
- Adopt Gotham as the shared source for MEŽS agent workflow, role, skill and repository conventions.
- Add value-driven planning, code-level Research & Design, owner confirmation before Development and Finalization, role-specific recursive validation, and post-finalization Workflow Reflection.
- Keep MEŽS-specific project, credential and isolated-testing instructions; move documentation and specifications under `.gotham/docs/`.
- No application runtime behavior changed.

### Verification and approval
- The owner explicitly authorized deployment. PR #76 merged into `main` as `918f5aa0d49ae1ec1bd2970a9907494c96f0ce3b`.
- Backup branch `backup/workflow-before-research-design` is identical to starting commit `b53bd5054e572172b85e51a188cac806569896d9`.
- Windows MEŽS Core run [46857064552](https://github.com/DreigoUndead/Mezhs/actions/runs/46857064552) on the merge commit passed JavaScript/provider tests, the Release solution build, V2 integration/admission contracts, SQLite migration, Core API lifecycle, rich-UI/Chromium regressions, Agent protocol/Executor smoke, and Agent API model/policy checks.
- The run failed at `tests/agent-web-shared-ui.ps1:142` in Agent Web UI/proxy regression. The same assertion failed on pre-task `main` SHA `07981ddadfd60da99d5b47a58466b2b9f6bfb491` in run [46628974707](https://github.com/DreigoUndead/Mezhs/actions/runs/46628974707), and on the PR candidate in run [46856010426](https://github.com/DreigoUndead/Mezhs/actions/runs/46856010426). The test script and relevant UI source files are identical across main and the task branch. This is a pre-existing main failure, not introduced by this task. Later CI stages were skipped.
- No task-specific live-provider test was selected or performed.

### Known limitations
- The pre-existing Agent Web UI assertion failure remains unresolved and outside this workflow/documentation task.
- A full local Markdown-link scan was not independently established.

## [0.11.2] - 2026-11-30

### Fixed
- Recognize nested ChatGPT CDN runtime assets during browser account request preparation.

### Changed
- Share stored-message projection between chat history and individual message endpoints.
- Preserve full browser transport errors and wrap multiline error details in the UI.
- Add a helper for copying matching mutable properties.

### Verification and approval
- The owner approved pushing the runtime fix and all pending changes to main.
- Signed-in Electron verification confirmed that the repaired filter accepted all 71 observed assets in each of three fresh renderers.
- The Common and ChatStore test applications passed.

### Known limitations
- Signed-in verification covered asset discovery. End-to-end conversation submission remains unverified.
- Full browser transport errors can include sensitive upstream details.

## [0.11.1] - 2026-11-30

### Added
- Consolidate rich UI parsing into one registry-driven document pipeline with registered tag handlers, bounded structural matching and versioned typed API contracts.
- Discover trusted TSX rich controls at build time without manual per-control frontend import maps.

### Changed
- Allow SH, ATTACH and DONE commands at document root or directly inside a document-root escape, while preserving whole-batch Agent policy and Interpreter authorization.
- Keep commands inside nested, unknown, malformed and opaque UI wrappers inert; render escaped text without exposing executable command spans.
- Treat server-side SVG as an opaque control and validate bounded SVG markup in the trusted frontend decoder.
- Archive the approved task plan and architecture under specifications/implemented.

### Verification and approval
- Owner explicitly approved merging PR #74 into main on 2026-11-30 (MEZS execution exec_e25bfed853ec491aa0f23b053aaf4685).
- Independent Step 4 Code Review PASS and Step 5 Testing PASS on the approved implementation, including isolated Agent protocol and Chromium checks.
- PR #74 hosted CI passed at task head 2a5aa20f; local final reconciliation passed Release solution build, Rich UI parser 163/163 and serial rich UI Node/Chromium batch 74/74.
- PR #74 merged into main as 9137e126; this version/changelog finalization is metadata-only.

### Known limitations
- A parallel rich UI browser batch intermittently failed group-deletion focus restoration (73/74), whereas isolated runs and the serial batch passed. The affected group-delete implementation and test are unchanged from prior main; exact cause is not established.
- Existing npm advisories and an unrelated WhatsApp CS0114 warning remain. Chromium acceptance used isolated profiles, not the owner active profile.
- Verification on the final release metadata commit is limited to release checks and subsequent hosted CI; earlier application test PASS results must not be misrepresented as final-SHA checks.

## [0.11.0] - 2026-11-30

### Added
- Introduce integration architecture V2 with typed provider contracts, shared account/browser session ownership, typed HTTP and incremental SSE/NDJSON transport, and integration contract tests.
- Move ChatGPT Account conversation processing, models, projects and file transfer into typed C# while retaining browser-native preparation hooks and signed transfer safeguards.
- Support per-turn best-effort Stop and explicit integration-returned model mismatch reporting.

### Changed
- Preserve distinct model IDs and effort options, local conversation recovery, admission Waiting semantics, provider boundaries, and the existing guest-provider paths.
- Isolate cancellation of concurrent consumers of a cached ChatGPT model catalog; retain model-cache invalidation on account switch and explicit refresh.

### Verification and approval
- Owner explicitly directed merging ChatGPT Account protocol minimization into integration-architecture-v2 and then into main on 2026-11-30, accepting the disclosed verification exceptions.
- Before main integration, the reconciled integration candidate passed 210/210 serial Node tests across 23 files, ChatGPT Account and Grok account flow checks, typed ChatGPT protocol, three integration contracts groups, architecture and Agent/provider lifetime checks, and a Release solution build (0 errors; one existing WhatsApp CS0114 warning).
- The integrated main release candidate passed 211/211 serial Node tests across 23 files, a production TypeScript/Vite build, ChatGPT Account and Grok account flows, typed ChatGPT protocol, conversation restoration, three integration contracts groups, architecture and Agent/provider lifetime checks, and a Release solution build (0 errors; one existing WhatsApp CS0114 warning). These were performed before the release metadata-only finalization, not against the final main commit SHA.

### Known limitations
- Independent authenticated live-provider Step 4 testing remains BLOCKED; intermittent first-turn native preparation and a previously observed served-model mismatch remain unresolved or unproven.
- Genuine remote provider-stop confirmation, complete guest and file-artifact live acceptance, and an independent final revision Code Review/Testing PASS were not established.
- One existing unrelated WhatsApp CS0114 warning and intermittent Chromium group-delete focus-restoration observation remain; exact-SHA hosted CI has not yet been established.

## [0.10.1] - 2026-11-27

### Fixed
- Generate chat and agent titles from only the first line of the first prompt, retaining the 200-character limit.
- Allow insertion anywhere within a full rename field by discarding excess trailing characters while preserving the caret.
- Preserve conversation activity timestamps and list positions when renaming chats or agents.

### Verification and approval
- Owner explicitly approved merging task revision `0b42d877e4931591b9d324cf0d068dffa38afed9` on 2026-11-27 under the Small / low-risk one-agent workflow.
- Final implementation passed Batman self-review, SQLite persistence tests, Agent API smoke tests, architecture checks, three Chromium browser scenarios and the full Release solution build.

### Known limitations
- The existing group-deletion browser focus-restoration assertion failed in an earlier local check, including without the new rename scenario. Hosted CI and authenticated live-provider testing were not verified. Existing dependency audit findings and the unrelated WhatsApp CS0114 warning remain.

## [0.10.0] - 2026-11-23

### Changed
- Replace implicit full `*.local.yaml` configuration copies with sparse Git-ignored `*.override.yaml` files for Core, Agent and shared instructions.
- Merge override mappings recursively and ID-bearing object lists by ID, allowing existing connections to be customized and new connections to be added without copying the full base configuration. Other lists replace their base value.
- Centralize implicit configuration loading in `LoadOverridableYaml`, which removes the matching legacy `*.local.yaml`, creates a comment-only override when missing and preserves existing override content. Explicit config paths remain exact and do not delete or apply adjacent personal files.

### Verification and approval
- Owner explicitly requested Deploy on 2026-11-23; PR #75 merged the approved task branch into `main` as `543eb65d35d24d0342896592ef6a8376a99ca693`.
- Under the owner's one-go workflow direction, self-review and automated checks passed: affected Release build with 0 warnings/errors, focused policy/config regression including all three legacy-file deletions, Core and Agent architecture checks, `git diff --check`, and Codegraph review with status `ok`.
- A full Release solution build passed before the final lifecycle consolidation; the final implementation received the affected project build and focused regressions. The later plan archival was documentation-only.

### Known limitations
- No independent review, live provider/browser testing or hosted PR CI run was required or performed. Existing npm audit findings were observed during the earlier full build; this release changes no dependencies.
- Legacy `*.local.yaml` values are intentionally not migrated: the first implicit/default load deletes those files. They are not recoverable through Git. Explicit configuration paths are unaffected.

## [0.9.3] - 2026-11-21

### Fixed
- Preserve registered inline rich UI elements in incomplete and split Markdown code fences, including citations, by using Markdig's actual fenced-code line slices when the block span covers only the opening delimiter.
- Keep the original UTF-16 source positions, independent visible rich children, inert unsupported controls, and root-only Agent command behavior.

### Verification and approval
- Owner explicitly instructed merging PR #68 on 2026-11-21; merged approved task branch at `8f59e12704dd15fe66d2dfc79268afa773bd7130` into `main` as `4ea913bd03bed2f965c562fb032e019002eb25cb`.
- Owner classified this as Small / low risk, waiving independent plan, code and testing agents. Self-review and local merged-implementation checks passed: 121/121 C# parser cases (with 0 expected first-chance parser exceptions), 64/64 Node and Chromium rich-UI checks, and `git diff --check`.
- Earlier task-branch Agent protocol verification passed, including rejected batch side-effect checks. MEŽS Core CI passed on earlier implementation-inclusive task commit `b122b7f5d38e81d24a834cb1c28e4f8999ffd777` (run 44738184927); this is not evidence of a final integrated CI pass.

### Known limitations
- Hosted MEŽS Core run 44828968760 for integrated implementation commit `92c4705435ecb1c5685ddc8d0eba8a3ecee23f3c` had not completed when the owner-approved PR was merged. Final Codegraph-only bot commit `8f59e12704dd15fe66d2dfc79268afa773bd7130` was not independently exercised by the local checks.
- No separate authenticated live-provider Electron desktop test was performed. Literal citation `refs` array behavior belongs to separate PR #66, not this fix.

## [0.9.2] - 2026-11-20

### Fixed
- Replace exceptions for expected Rich UI parser validation failures with explicit bounded failure results; retain fail-closed Agent command handling, inert Unknown/SVG fallback, diagnostic output and resource limits.
- Preserve existing parser AST and command-candidate behavior while eliminating routine debugger first-chance exception noise.
- Make first-chance regression tests resilient to parser type and namespace renames by inspecting stack-frame declaring types instead of a hardcoded class-name string.

### Verification and approval
- Owner explicitly approved merging PR #72 on 2026-11-20. The task merged into `main` as `24b4519bf0634f14bec3116be6c0f158d8b022f0`; plan and verification were archived under `specifications/implemented/parser-expected-failures-no-exceptions/`.
- Single-agent, **non-independent** self-review and developer tests followed the owner's explicit workflow override.
- The Release build succeeded with 0 errors and one unrelated WhatsApp CS0114 warning. C# parser tests passed 121/121 with 0 expected parser first-chance exceptions. Relevant browser tests passed 66/66 and provider JavaScript tests passed 120/120.
- Read-only historical replay of 6,666 assistant messages matched the original parser with 0 AST and command differences across 8,325 candidates; parser first-chance exceptions dropped from 310 to 0. Unicode differential matched all 2,214 cases.
- The implementation commit `6d979bdccad32f0df411d3664058cf9217f5b2a2` passed the hosted MEŽS Core workflow (run 44776810417). A positive-control test of the original parser DLL detected 27 first-chance exceptions, compared with 0 on the updated parser.

### Known limitations
- Final bot-only Codegraph commit `b91836d0ddb3aec81744378f22a59c2216fec8f1` had a **failed** MEŽS Core workflow (run 44785761061); its cause was not established. Its code diff from the approved archived head is limited to `.agents/codegraph/graph.json`. No passing Core CI result was established for the final merged PR head.
- Unrelated `tests/group-delete-browser.test.cjs` focus-restoration check failed in isolation; it was not counted as passing or fixed in this task.
- Independent review and live authenticated desktop testing were not performed under the owner's one-agent override.

## [0.9.1] - 2026-11-20

### Changed
- Replace fragmented development-agent instructions with a reusable role-based workflow covering proportional planning, independent review, development, testing, Deploy and release versioning.
- Keep task-plan decisions and meaningful changes across clean agent handoffs, with neutral next-role prompts and explicit owner approval before merging.
- Separate MEŽS-specific agent creation, execution and isolated live-test guidance from generic workflow instructions.
- Remove obsolete workflow files, update active links and PR guidance, and archive the approved plan under `specifications/implemented/` during Deploy.
- Reconcile `docs/agent-tools.md` with the current Agent command protocol after integrating `main`; retain automated Codegraph generation without manual graph edits.

### Verification and approval
- Owner explicitly instructed merging PR #70 on 2026-11-20; task branch head `b93d431373f94aa146309e8b905e3a785c76f0cc` was merged in `a9a49787cd743d0b2bb111c7f24e497dfee30f50`.
- MEŽS Core Windows CI passed at prior head `84819605a2947693e7b522dbf6a51a396859ea98` (run `44651604501`); the final branch commit was documentation-only plan archival and its Core CI was in progress when the merge was authorized.
- Codegraph regeneration passed on the final branch commit (run `44733417298`). Relative Markdown targets in 65 files were checked with no missing paths.
- No application source behavior was changed by this task.

### Known limitations
- A fresh independent integrated Code Review after branch synchronization was not completed; the owner directed merging with that gap disclosed.
- No separate local live application testing was performed for this documentation refactor. Final archived-head Core CI had not completed when the merge was performed.

## [0.9.0] - 2026-11-20

### Added
- Automatically regenerate and commit Codegraph on non-main task-branch pushes when the generated graph changes.

### Changed
- Pin Codegraph 3.0.0 and native dependency 2.0.0; reject degraded parser output before committing.
- Use graph-only bot commits, branch-specific concurrency and non-force pushes; prevent graph-only self-trigger loops.
- Preserve the manual exporter as a fallback and require verification against the final branch SHA.

### Verification and approval
- Independent High-risk final testing PASS at PR #67 head d29cad9b00ff5c8d94cef62e4366aff19b580d6a against main ed98bb5c3f9c0a07fbf6589b4b6819fdba0519ee.
- Windows Codegraph workflow run 44623330636 succeeded; independent testing evidence: https://github.com/DreigoUndead/Mezhs/pull/67#issuecomment-7025777531
- Owner explicitly approved merging PR #67 on 2026-11-20 and overrode the uncompleted independent code-review gate.

### Known limitations
- Independent code review PASS was not recorded before the owner-approved merge.
- Full hosted Core CI did not pass on the bot-created final SHA. Available local exact-SHA regressions passed; Agent runtime resilience remained environment-blocked by missing PowerShell 7.
- Git race and degraded-output tests used the actual workflow Bash step and disposable local Git fixtures, not a hosted concurrency test.

## [0.8.3] - 2026-11-19

### Fixed
- Match complete rich UI and Agent command tags independently of line placement, with balanced containers and fail-closed command authorization.
- Show unsupported, malformed and invalid rich controls as inert Unknown diagnostics while preserving valid registered children and independent UI siblings.
- Keep SH, ATTACH and DONE root-only inside known and Unknown wrappers, SVG, escape and opaque editors; reject invalid command batches before side effects.
- Preserve indented rich layouts, ordinary Markdown tables and fenced content, and safely interpret bounded data-only style objects.

### Verification and approval
- Independent High-risk full-diff code review PASS; the owner accepted malformed nested model HTML rendering as a non-blocking presentation limitation.
- Independent Windows final testing PASS at PR #64 head c5126c04c1e2f20bfd01731c16548cf3a0ce2888 against main d4a782e18bde189e63d8e0c83007209398f9860f: Release build, 97 C# parser checks, 67 Chromium/Node tests, 19 shared UI tests, 9 adversarial parser and 11 live Chromium checks, real Agent protocol/policy/attachment and hosted failure-path tests.
- Verification details: https://github.com/DreigoUndead/Mezhs/pull/64#issuecomment-7021222114
- Project owner explicitly approved merging the completed PR #64 on 2026-11-19.

### Known limitations
- No full authenticated live-provider Electron desktop session was tested; Windows application hosts and real headless Chromium were exercised using isolated controlled integration responses.

## [0.8.2] — 2026-11-17

### Fixed
- Keep typing responsive in long Agent and ordinary chat histories by moving unsent per-conversation drafts out of the application-level render state and subscribing only the relevant composer controls.
- Preserve draft handoff, newer edits and failed-send restoration across new chats, existing chats and asynchronous submissions.
- Skip unchanged Agent chat-list polling renders while retaining active execution elapsed-time updates; restore ordinary transcript and execution-history JSX without manually maintained large memoization wrappers.

### Verification and approval
- Independent Standard code review **PASS** for PR #63 at `b9a791e17418e1a95edb52009f7498d50822bf8b`.
- Exact-head MEŽS Core Windows CI **PASS** (run `43963941068`), including frontend builds, real Chromium Agent long-history typing/render isolation, unchanged polling, live transcript updates, scoped drafts and existing handoff/restore/scroll regressions, plus Core/Agent/provider checks.
- No separate independent final-testing execution; owner explicitly approved merging this reviewed, CI-green candidate on 2026-11-17.
- Owner-approved PR #63 merge commit: `f50fb9bf7a02c9a7569423076243c47b7ca45672`.

### Known limitations
- Automated checks establish render isolation, not measured end-to-end keyboard latency in the owner's live Windows app; ordinary chat draft isolation is also covered by a scoped harness rather than direct parent-render instrumentation of the full chat app.

## [0.8.1] — 2026-11-16

### Changed
- Distinguish MEŽS-owned integration admission waits: capacity displays `Waiting for integration slot (N/N)…` (occupied slots / configured limit) and configured start spacing displays `Waiting for integration start interval…`.
- Keep Agent execution status Running while an admitted provider reports waiting, thinking, or progress; use neutral `Continuing after command result…` wording for other follow-up activity.
- Expose transient admission reason and positive `maxParallel` in Agent chat list/detail for the exact active running execution and model message. No persisted status or concurrency/scheduler changes.

### Verification and approval
- Independent Standard code review PASS at `406adb0bd193c33751155f5f1f8206e24818031e` (PR #62).
- MEŽS Core CI PASS on that exact head (GitHub Actions run `43839565954`), including real-host admission-projection and real-Chromium Agent status regressions, with .NET and Agent Web builds.
- No separate independent final-testing cycle; owner accepted the reviewed scope and green CI and explicitly authorized merging PR #62 on 2026-11-16.
- Owner-approved merge commit: `8457c462f5c65805047dc1be84096687e9db2788`.

### Known limitations
- `N/N` shows fully occupied integration slots, not queue position. The real-host admission test covers `1/1`; the Chromium UI tests the `3/3` label with a mock API.

## [0.8.0] — 2026-11-16

### Added
- Canonical, bounded C# Rich UI/Markdown parser and typed document contract shared by ordinary chat and Agent responses.
- Safe declarative layouts, text, citations, charts and SVG rendering; editable raw `CodeBlock` and `WritingBlock`; and host-owned radio question controls.
- Validated structural/list contexts for nested Agent shell and attachment commands, with global `DONE` ordering.

### Changed
- Replace competing frontend markup/expression processing with a single C# source of truth and typed React rendering. Unsupported or provisional markup remains inert.
- Harden command authorization, Markdown literal/opaque boundaries, SVG/URL restrictions, and rejection of invalid command-bearing documents before side effects.
- Synchronize `docs/supported-rich-ui.md` with supported declarative syntax; retain the canonical Agent protocol reference in `docs/agent-tools.md`.

### Verification and approval
- Independent High-risk code review **PASS** at `4558c76618567519204f676161967e722715169b` (PR #53 review `5916965055`).
- MEŽS Core GitHub Actions on that exact head: **SUCCESS**, run `43757137455`.
- **Independent final testing on that exact head was not run.** The owner explicitly overrode this High-risk workflow gate on 2026-11-16 and authorized merging PR #53. Earlier independent final-testing evidence applied only to an earlier commit; it is not claimed as current-head signoff.
- Owner-approved PR #53 merge: `0de3c60ed7f173c8c2bffc6aa5cd4ed44c34ec76`.

### Known limitations
- The Rich UI contract is a finite declarative subset, not arbitrary JavaScript/React/MDX execution. Adversarial independent final testing after the latest review remains unperformed under the owner's explicit override.

## [0.7.0] — 2026-11-15

### Added
- Shared `instructions.yaml` with a single `mezhs_default` text block referenced from all three default Agent policies.
- Automatic adjacent, Git-ignored personal `mezhs.local.yaml`, `agent.local.yaml`, and `instructions.local.yaml` copies on implicit startup; existing personal edits survive subsequent starts.
- Host operating-system substitution for `{OS}` when composing an Agent's initial prompt, without mutating stored policy snapshots.
- Canonical Agent tools and command-protocol reference at `docs/agent-tools.md`.

### Changed
- Honor explicit `--config` and `--mezhs-config` paths without creating or redirecting to implicit personal copies. Explicit Agent configurations can load an adjacent instruction sidecar when referenced.
- Resolve direct whole-field `{id}` instruction references while keeping ordinary literal braces inert; reject malformed, missing, duplicate and nested references with diagnostics.
- Update setup/configuration guidance, relevant Agent runtime specification, and release-stage reference-document maintenance policy. Keep version/changelog updates at release finalization only.

### Tests
- Independent Standard code review PASS at `097d5ef3934ac020351fdd162b9e1a1b9d9ec7b5`.
- Independent final testing PASS: Agent and solution Release builds, policy/prompt/negative-path regressions, clean standalone publish and two startup runs, personal edits preserved, explicit config and invalid-reference paths, API/command protocol, 78 frontend tests, concurrent execution/cancellation and restart/recovery. Evidence: PR #61, comment `6897003759`.
- Exact-head GitHub Actions MEŽS Core CI PASS: run `43724564043`.

### Known limitations
- On Windows PowerShell 5.1, independently executed policy and resilience scripts needed temporary UTF-8 BOM / HTTP status compatibility wrappers; the unchanged repository tests passed in the intended PowerShell CI environment.
- Codegraph regeneration was unavailable for this task. Browser provider sessions were covered through existing CI and controlled regressions rather than independently verified live authenticated sessions.

## [0.6.0] — 2026-11-15

### Added
- Transient Agent **Waiting** status (orange dot) while an Agent-owned model message is genuinely blocked by its browser integration's configured capacity or start-spacing gate; return to **Running** immediately upon admission.
- Dedicated per-send admission signals and exact Agent execution/message association, without persisting Waiting or introducing a second scheduler.
- Independent Core config flag `--mezhs-config <path>` for Agent API and startup validation of policy connection IDs against Core-owned connections.

### Changed
- Make `mezhs.yaml` the sole owner of Core connections, provider settings, integration workspaces/model defaults, and `maxParallel` / `minInterval` limits. Keep Agent-only listener, execution workspace, storage and policy overrides in `agent.yaml`; reject obsolete Core sections with a migration error.
- Compose normal Core API services and Agent features in a single Agent API host and shared `IntegrationRegistry`, preserving the standalone Core API and loopback-only Agent listener. Independent processes do not coordinate browser admission.
- Preserve explicit execution model, policy default and Core connection default precedence; preserve provider-default selection, existing-chat inheritance and connection overrides.
- Keep provider-reported activity, including `waiting`/thinking/progress, separate from admission-based Agent status, and preserve unread/terminal/cancellation status precedence.

### Tests
- Independent High-risk code review PASS at implementation `bc55e64fb6b94212712be193bec12f467b2b687f`.
- Independent testing PASS: 16 executed checks for config/DI, capacity and 5-second spacing, Agent/ordinary chat admission, status projection, cancellation/error/recovery, Chromium UI/accessibility, model precedence, file attachments, graceful shutdown and scoped builds. Full evidence and execution IDs: `specifications/implemented/integration-config-ownership-wait-status/verification.md`.
- GitHub Actions MEŽS Core CI passed for the reviewed branch head `f37adf1e509cff8c3a7cfd5025e537750467ed52` (run 43714317064).

### Known limitations
- Windows PowerShell 5.1 cannot execute the unmodified resilience script's `-SkipHttpErrorCheck`; equivalent assertions passed with a temporary compatibility wrapper. Negative-startup process termination was inconclusive in one harness, while direct missing-file loader rejection passed.
- Live authenticated/guest Electron provider sessions were not exercised during independent verification; browser admission and Agent status integration were validated using controlled providers and isolated Chromium UI.
- Browser admission sharing applies only within the owning API process; separately running Core and Agent API instances do not share gates. Asynchronous remote-provider cancellation remains best-effort.

## [0.5.1] — 2026-11-14

### Changed
- Compact Agent execution-status dots in the sidebar and selected-chat header reveal their text on hover or keyboard focus, with accessible labels/tooltips and reduced-motion support; remove the duplicate static header execution badge.
- Show completed Agent executions as unread (blue) until their conversation is opened (green). Track the last viewed root execution ID per chat in browser-local storage; automatically mark a completion read while its conversation is selected.
- Extend the existing batched Agent chat projection with the matching root execution ID without new per-chat status requests; preserve active/paused/terminal status precedence. Regular API Web remains unchanged.

### Tests
- Independent Standard code review and targeted verification PASS on PR #56 at `4c43b0897999072675cc7f81999d9852b9b67f3c`, including Chromium unread/focus checks, shared UI regressions, live Agent API smoke, frontend and .NET builds.
- MEŽS Core CI passed at the tested commit.

### Known limitations
- Read markers are local to each browser origin; they are not synchronized between devices or tabs, and concurrent tabs may overwrite the stored marker map.
- A related group-deletion Chromium test failed once in a parallel run, then passed in isolated runs, on the unchanged base, and in the final sequential suite; the intermittent cause was not established.
- Unread UI Chromium tests use mock API responses and reduced-motion mode; the live Agent API projection was verified separately.

## [0.5.0] — 2026-11-13

### Added
- Parallel local model sends for separate browser-backed ChatIds, with independent authenticated Electron windows inside one shared connection-owned host and fresh isolated guest sessions for each turn.
- Per-connection browser limits: `maxParallel` (default 1; 0 unlimited) and `minInterval` (milliseconds; default 0), enforced by a cancellation-aware admission gate.
- Accessible Agent execution status indicators in the sidebar and selected-chat header, backed by batched existing execution state.

### Changed
- Share account authentication without serializing entire model turns; deduplicate interactive login attempts and retain per-chat cancellation and progress routing.
- Retain an Agent's browser conversation context through model-to-shell-to-model cycles and release it at execution end; retire ordinary chat windows after sends.
- Configure ChatGPT Account for two concurrent local sends spaced by at least 5 seconds; explicitly retain 1/0 defaults for ChatGPT Guest, Gemini Guest and Grok Account.
- Rename the unreleased `minIntervalBetweenStartsMs` setting to `minInterval`; the old key is not accepted.

### Tests
- Independent high-risk review and automated testing of the implementation prior to the final configuration follow-up, followed by targeted limits, cancellation, Electron context, Agent lifetime and Release solution checks on the final candidate; CI passed on the final candidate.

### Known limitations
- Real authenticated concurrent provider responses, simultaneous different served models/efforts, and full Electron GUI/resource measurements were not independently verified.
- Browser cancellation stops local work best-effort; remote provider processing may continue. Dead Electron hosts are not automatically restarted.
- Existing account-level ChatGPT model-preference mutation remains until live provider evidence warrants changing it.

## [0.4.1] — 2026-11-13

### Changed
- Instruct MEŽS agents to prefer the internal GitHub tool when available for the task.
- Remove the overlapping GitHub-tool clause from general coding guidance while preserving local working-tree instructions.

No application runtime changes were made by this release.

## [0.4.0] — 2026-11-10

### Added
- Three-choice group deletion dialog in regular API Web: unassign conversations, permanently delete group conversations, or cancel, with the current group count and clear retention disclosures.
- Native accessible modal with keyboard focus management, request timeouts, pre-deletion membership reconfirmation, and best-effort reconciliation after uncertain server responses.

### Changed
- Reuse existing Core/Agent chat deletion and category removal APIs without changing Agent Web group deletion behavior or existing Agent/Core partial-failure semantics.
- Handle case-insensitive group identifiers consistently in filtering, counts, and deletion.

### Tests
- Add Chromium group-deletion regression scenarios for modal focus, changed membership, lost responses, interrupted requests, mixed-case IDs, and successful deletion.
- Extend shared UI regression checks. Developer CI passed; separate high-risk independent testing was explicitly waived by the owner.

### Known limitations
- Group membership validation is not atomic with ID-based deletion: a conversation moved to another group after the final preflight may still be deleted. This owner-accepted risk is documented in the implementation plan and current specification.

## [0.3.1] — 2026-11-10

### Changed
- Automatically select newly created groups in the regular API Web UI after successful creation and category refresh, using the server-returned category ID.
- Preserve Agent Web's existing group-creation selection behavior.

### Tests
- Update shared UI regression assertions for the regular API Web group-selection behavior.

## [0.3.0] — 2026-11-10

### Added
- Safe, bounded SVG rendering for model replies.
- Restricted interactive DIL questions with guarded host submission.
- Rich UI documentation, security regressions, and Chromium coverage.

### Changed
- Improved supported rich Markdown rendering while keeping unsupported markup inert.

## [0.2.1] — 2026-11-09

### Added
- Observed Agent activity-stage durations and shell command durations in downloadable debug logs, with timing interpretation guidance.
- Progress reporting for ChatGPT Account browser session acquisition, authentication, model selection, turn preparation, submission and final response retrieval.

### Changed
- Clarify Agent waiting and command-result fallback labels without changing submission, execution, connection serialization or persistence behavior.
- Extend ChatGPT Account progress regression coverage.

## [0.2.0] — 2026-11-07

### Added
- Agent and base Web chat management: search, categories/groups, renaming, activity information, and confirmed single/bulk deletion.
- Core SQLite chat, message, category, and remote-state persistence with one-time transactional import of existing JSON and JSONL history.

### Changed
- Simplify Agent chat deletion to request cancellation of Agent work and associated Executor shells, then delete Agent data followed by Core chat data in separate transactions without waiting for shell completion.
- Preserve Executor execution history, unrelated uploaded files, and legacy chat files retained as migration backups.
- Require task-branch-first planning, documentation, workflow, and implementation changes; keep `main` release-only.

### Fixed
- Chat/group UI synchronization and deletion disclosures, atomic SQLite message admission, orphaned legacy message-log migration handling, and successful staged attachments after deletion-guard removal.
- Windows PowerShell 5.1 API, architecture, and Executor lifecycle test compatibility.

## [0.1.4] — 2026-11-05

### Changed
- Start each next-role prompt with the task name and role; keep handoffs generic, minimal and free of prior-review steering.
- Have code reviewers correct issues and hand off to a fresh independent reviewer until PASS.
- Require initial feasibility, complexity, risk and conflict assessment; summarize proposed plans before committing and notify the owner before plan-review edits.
- Simplify development workflow instructions by removing duplicated handoff guidance.

No application runtime changes were made by this release.

## [0.1.3] — 2026-11-05

### Fixed
- Refresh local web library dependencies before Agent Web and Web UI builds, preventing stale installed copies from causing TypeScript export and component-prop errors.
- Preserve package lockfiles during build-time npm dependency reconciliation.

## [0.1.2] — 2026-11-05

### Fixed
- Isolated drafts across chats and agents; retained edits made during pending requests and restored prompts after failed submissions.
- Preserved user prompt numbering, whitespace and line breaks.
- Corrected scroll restoration, bottom-follow behavior and asynchronous conversation-history loading.
- Prevented stale chat requests from overwriting a different selected conversation.

### Added
- Conditional scroll-to-top and scroll-to-bottom controls.
- Safe rich-response rendering improvements for captions, inline titles and supported chart data.
- Chromium regression tests for drafts, scrolling, resizing, attachments and agent execution history.

## [0.1.1] — 2026-11-05

### Added
- Risk-based development workflow for Small, Standard and High-risk changes, with explicit owner approval before implementation merges.
- Agent guidance for planning, coding, code review, testing and release; task handoffs, final-specification tracking and a project-facing getting-started guide.

### Changed
- Review before final testing; allow one-chat handling for trivial changes and independent agents where risk warrants.
- Consolidated the agent entrypoint and engineering sanity checks; separated historical backlog from workflow instructions.
- Release versions and changelog entries are finalized only once when merging into `main`.

No application runtime changes were made by this release.
