# Specification

Defines the format and maintenance rules for task plans and specifications.

## Task plan format

Keep the record proportional to the task. Use a written plan when
preserving it adds value; otherwise use a brief task description.

```markdown
# [Task title]

ID: [task-id]
Branch: [task-branch]

## What

[Scope, constraints and exclusions.]

## Why

[Problem being solved and intended outcome.]

## Acceptance criteria

- [ ] [Observable result]

## How

[Code-level design and rationale, or link to design.md.
Link research.md when substantial research is worth preserving.]

## Steps

1. **[Role]** — [Objective, expected deliverable and value]
   - Dependencies: [If any]
   - Agent: [Current or fresh; reason for boundary]
   - Done when: [Observable completion condition]

[Justification for meaningful omissions. Identify both owner
confirmation points, before Development and before Deploy.]

## Verification

[Selected checks, including live testing where applicable, and why.]

## Changes

[Changes and new decisions made after the initial plan.]
```

Include only the roles and steps that add value. Use
[Research & Design](research-design.md) for the code-level proposal,
including affected files and symbols, footprint and rationale.
Leave ordinary implementation details to the Developer.

Keep the plan and design in the task folder. Preserve linked design
and research artifacts with the archived plan at deployment. Keep
the active design consistent with accepted decisions; document
consequential deviations. Record owner confirmations and the approved
plan/design or implementation revision.

## Updating the specification

Keep the main sections consistent with the current accepted
requirements, approach and implementation.

Record each meaningful addition or change in the `Changes` section,
including changes to scope, approach, role steps, verification,
accepted limitations or decisions.

Ordinary wording and formatting corrections do not need entries.

Use a concise entry:

```markdown
### [Date] — [Change title]

**Change:** [What changed]
**Reason:** [Why it changed]
**Authority:** [Who decided or approved it, with reference]
**Trade-off:** [Accepted consequence, if any]
**Supersedes:** [Earlier decision, if any]
```

Omit fields that do not apply.

## Decision continuity

- Keep the active requirements in the main sections of the plan.
- Preserve the rationale for superseded decisions in `Changes`.
- Distinguish proposed changes from accepted decisions.
- Do not silently reverse an accepted decision or reintroduce a
  previously rejected approach.
- Reconsider a decision when materially new evidence or requirements
  justify it. Identify what changed.
- Obtain owner approval before changing an owner-approved requirement,
  guarantee or consequential architectural decision.

The plan remains the source of truth for its task. Avoid duplicating
its decisions across multiple documents or turning its Changes
section into a transcript of ordinary implementation work.
