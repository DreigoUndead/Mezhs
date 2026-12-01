# Research & Design and value-driven development workflow

ID: workflow-research-design-reflection
Branch: workflow-research-design-reflection

## What

Replace task classifications with value-based step selection and agent
allocation. Add Research & Design, pre-development confirmation,
role-specific recursion, post-finalization Workflow Reflection and Robin.
Use Gotham as the shared workflow source instead of hosting generic instructions in MEŽS.
Preserve existing engineering principles, isolation and credential
procedures, release mechanics and owner authority.

This is a documentation/workflow change only; no application or runtime
behavior is changed. The owner requested a branch, backup and draft
followed by review.

## Why

Catch poor architectural decisions before implementation, reduce
unnecessary execution costs, and learn from completed tasks. Keep
approval and validation proportional without sacrificing judgment.

## Acceptance criteria

- [ ] Workflow and role instructions consistently describe the agreed
  value-based process, without Small/Standard/High-risk tiers.
- [ ] Design is a justified code-level proposal; approval is required
  before Development and before Finalization by default.
- [ ] Recursive validation separates outcome from the need for fresh
  validation, using role-specific criteria.
- [ ] Reflection evaluates execution costs, justified omissions and
  improvements; persists valuable reports only, with narrowly scoped
  authority to commit those reports to main.
- [ ] Batman and Robin encourage judgment within owner authority.
- [ ] Planning sanity-checks the request and respects informed owner
  decisions; no unsolicited follow-up tasks.
- [ ] Existing environment, testing credential safeguards and release
  procedures are preserved.

## How

Use [Gotham](https://github.com/DreigoUndead/Gotham/blob/main/AGENTS.md) as the authoritative source of shared
workflow, roles, Batman, Robin, skills and conventions. Remove the local
copies. Reference Gotham from root AGENTS.md and active consumers.

Keep project-specific instructions in `.agents/project.md`.
Keep `.agents/mezhs-testing.md` for isolation and `.agents/credentials.md`
for authorized credential sharing. Move integration diagnostics to
`.docs/reference/`. Use the Gotham MEŽS environment profile for agent
creation, history and completion policy. Use Gotham's documentation
structure and default repository strategy. Retain the current behavior
specifications in `.docs/specifications/current/`.

Update the README, PR template, agent tool reference, backlog and active
plans that reference removed instruction files. Move documentation and
specifications into `.docs/`. Update affected links, runtime instruction
URLs and tests that read documentation. Preserve historical task records
and agreed task-specific verification obligations.

Do not rewrite historical plans or change runtime policies, source,
VERSION or CHANGELOG on the task branch.

## Steps

1. **Plan / Research & Design / Development** — owner-directed drafting
   following the Grill Me discussion. Preserve the prior workflow at
   `backup/workflow-before-research-design` (base
   `b53bd5054e572172b85e51a188cac806569896d9`). Prepare the review
   candidate on the task branch in the current chat.
2. **Review** — owner reviews the draft and decides whether additional
   independent validation or corrections are valuable. No merge before
   explicit approval.
3. **Finalize** — only after owner approval; follow the approved release
   process.
4. **Workflow Reflection** — after successful Finalization; assess actual
   execution and preserve findings if valuable.

Separate runtime Testing is not selected for this documentation-only
draft; consistency checks and owner review are appropriate. The owner
may request fresh review or further verification.

## Verification

- Compare the backup against the starting commit.
- Compare the task branch against its base and check the affected
  files for obsolete classification references.
- Preserve the existing credential and isolated testing procedures.
- Check local Markdown links, shared Gotham references and approval/recursion continuity across
  active instructions.
- Confirm main and release metadata are untouched by drafting.

## Changes

### 2026-12-01 — Owner-directed draft

**Change:** Create the backup and working branches and prepare the
workflow documents before review.
**Reason:** Owner requested implementation of the agreed workflow as a
review candidate.
**Authority:** Owner's request to create a branch, back up the old
workflow, write the new one and proceed with review afterward.

### 2026-12-01 — Review corrections

**Change:** Consolidate common workflow rules, step types, outcomes,
recursion criteria and gates into workflow.md. Keep role files focused
on their deliverables. Put request sanity-checking in Robin and the
technical merits of requests in Batman. Restore artifact persistence,
revision-pinned handoffs and repeated-design-failure reassessment.
Reassess materially invalidated reviews and preserve existing agreed
validation requirements. Use existing execution IDs for Reflection;
add no runtime tracking mechanism or completion-policy change.
**Reason:** Owner review and static regression findings; avoid duplicated
rules and improve maintainability.
**Authority:** Owner accepted regression findings except that the
completion-policy interaction is only a reminder, and requested
centralization and deduplication.

### 2026-12-01 — Rule ownership and executable steps

**Change:** Require Batman and Robin through workflow.md only. Move
step-value and fresh-agent questions to Robin. Require the Planner to
create and justify an ordered sequence of executable task steps.
**Reason:** Owner review identified duplicated references and insufficiently
explicit planning instructions.
**Authority:** Owner review points 1–4. ASD-STE100 usage is being evaluated;
no strict conformance requirement has been introduced.

### 2026-12-01 — Simplified Technical English

**Change:** Apply ASD-STE100-inspired writing principles to the active
workflow instructions. Define the principles for future instruction
updates in AGENTS.md. Preserve the detailed credential and browser
isolation procedures without rewriting them.
**Reason:** Make instructions clear, direct and consistent without
introducing a formal compliance requirement or changing behavior.
**Authority:** Owner approved the proposed use of ASD-STE100 principles.

### 2026-12-01 — Established workflow review

**Change:** Prefer applicable connected Git tools. Expand Code Review
recursion criteria and reject blocker transfers. Reevaluate remaining
steps through Planning when risk, complexity or uncertainty changes.
Record revised steps and obtain approval for changes to agreed workflow
obligations. Evaluate acceptance criteria during validation and report
all dispositions before Deploy. Treat design signatures as logical
structure, not exact implementation contracts. Reassess verification
when the release base changes. Remove guidance for unsuccessful-task
Reflection. Ask Robin whether independently verifiable subdivisions
reduce execution cost. Define how to update workflow instructions.
**Reason:** Preserve verification guarantees and adaptability without
adding unnecessary roles or process requirements.
**Authority:** Owner accepted review points 1 and 4.1–4.7, requested
step planning reuse and workflow update guidance, and approved only
point 5.2 from the additional methodology proposals.

### 2026-12-01 — Instruction responsibility cleanup

**Change:** Define the responsibility of each active workflow instruction.
Centralize repository authority, approvals, recursion and common evidence
in Workflow. Keep step planning in Planning and artifact storage in
Specification. Keep technical and execution judgment in Batman and Robin.
Move isolated MEŽS test procedures to `.agents/mezhs-testing.md`.
Preserve dated live observations in [testing-evidence.md](testing-evidence.md).
Keep release metadata in Versioning and the PR template focused on evidence.
**Reason:** Remove duplicate rules and mixed responsibilities without
changing agreed workflow behavior or testing safeguards.
**Authority:** Owner approved the responsibility cleanup.

### 2026-12-01 — Adopt Gotham

**Change:** Move shared instruction ownership to Gotham. Replace local
generic instructions with a reference from AGENTS.md. Keep MEŽS product
testing, diagnostics, current specifications and release conventions.
Update active instruction references. Keep historical records unchanged.
**Reason:** Reuse one workflow across projects and avoid maintaining
duplicate instructions.
**Authority:** Owner requested the Gotham migration on this branch.
**Trade-off:** Keep existing docs and specifications paths as explicit
overrides to avoid a separate repository-wide relocation. Include release
reference documentation in the approved implementation candidate.
**Verification:** Static reference and tree checks; no runtime behavior
change or live agent execution is claimed.

### 2026-12-01 — Adopt the Gotham documentation structure

**Change:** Move documentation, technical references and all specifications
to `.docs/`. Remove the project path overrides. Add a documentation index.
Update active path references, runtime instruction URLs and the rich-UI
documentation test.
**Reason:** Owner requested the complete documentation relocation rather
than retaining the old paths.
**Authority:** Owner directed the migration on this branch.
**Trade-off:** Historical path mentions in archived plans and changelog
entries remain as recorded. Preserve the current specification category.
The runtime instruction URLs target main and become usable after integration.
**Verification:** Compare source and destination trees, check local links
and confirm relocated historical records retain their contents.
Runtime and test execution are not claimed.

### 2026-12-01 — Credential sharing across worktrees

**Change:** Move credential and browser-profile procedures from
`.agents/mezhs-testing.md` to `.agents/credentials.md`. Reference the new
file from project and testing instructions. Define how to locate, verify,
reference and clean up authorized credential sources in new worktrees.
Preserve inactive-profile exclusivity and the explicit one-use VSS
authorization requirement.
**Reason:** Ignored files do not appear in new worktrees automatically.
Credential access must have one discoverable owner independent of Testing.
**Authority:** Owner requested a workflow file for sharing credentials in
new worktrees.
**Verification:** Static documentation and reference checks only. No
credential values accessed, linked or copied; no live authentication claimed.

The draft is not yet approved for release.
