# Deploy

Finalize the owner-approved release.

## Release candidate

- Task branch, PR or commit and a summary of delivered behavior,
  code changes and consequential design deviations.
- Actual validation outcomes, verification evidence, known
  limitations and remaining risks.
- Proposed release notes and version change when applicable.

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

If finalization fails, report the actual state rather than claiming
release success.
