# Deploy

Finalize the owner-approved release. The last selected implementation
or validation step is responsible for presenting the candidate for
approval; a separate Deploy agent is not required.

## Before approval

- Present the task branch, PR or commit and a summary of delivered
  behavior, code changes and consequential design deviations.
- Report actual validation outcomes, verification evidence, known
  limitations and remaining risks.
- Propose release notes and a version change when applicable.

Request explicit owner approval to merge the completed change into
`main` and stop. Follow the owner authority rules in
[Workflow](workflow.md). Plan and design confirmation is not merge
approval.

## Finalization

After approval:

1. Confirm the implementation still matches the approved candidate
   and check current `main` for merge conflicts.
2. Move the task folder, if present, from
   `specifications/planned/<id>/` to
   `specifications/implemented/<id>/` on the task branch, preserving
   the plan, design and research. Ensure archival does not alter the
   implementation.
3. Merge the approved task into `main` and finalize the release
   following [Versioning](versioning.md).
4. Verify the released revision and clean up the merged task branch.

If the implementation changes materially after approval, obtain renewed
owner approval before merging. If finalization fails, report the
actual state rather than claiming release success.

After successful deployment, continue to
[Workflow Reflection](reflection.md) using the planned agent boundary.
