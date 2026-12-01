# Deploy

## Responsibility

Prepare release candidates and finalize approved releases.

## Release candidate

- Task branch, PR or commit.
- Summary of delivered behavior, code changes and consequential design deviations.
- Actual validation outcomes, verification evidence, known limitations and remaining risks.
- Disposition of every acceptance criterion, including unmet or unverified criteria.
- Proposed release notes and version change when applicable.

## Finalization

After approval:

1. Confirm that the implementation still matches the approved candidate.
   Check current `main` for merge conflicts.
   If the base revision changed, assess the impact on previous verification.
   Repeat checks affected by the changes before release.
2. If the task folder exists, archive it on the task branch according to
   [Specification](specification.md). Do not alter the implementation.
3. Merge the approved task into `main`.
   Finalize the release according to [Versioning](versioning.md).
4. Verify the released revision. Clean up the merged task branch.

If finalization fails, report the actual state.
Do not claim release success.
