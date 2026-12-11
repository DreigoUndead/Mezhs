# Versioning

Versioning defines how an approved release receives its
version, changelog entry and tag.

## Release rules

- Completed, owner-approved tasks are integrated into `feature`.
  Task finalization does not create a release, version bump or tag.
- Publish releases from `feature` to `main` only with explicit owner
  approval of the release candidate. One approved release produces one
  version, regardless of the number of integrated tasks.
- Planning-only changes do not create a release.
- Do not modify [VERSION](../../../VERSION) or
  [CHANGELOG.md](../../../CHANGELOG.md) in development commits.
- Propose a bump type (MAJOR, MINOR or PATCH), but determine
  the actual version from the latest `main` at release time.
- Include all release metadata in the release commit.
- Integrate the approved feature revision into the latest main without
  overwriting either branch; verify the release candidate.
- Publish main and its v<version> release tag atomically without force.
- Keep feature as a persistent branch. Do not delete it after release.
- Never increment the version twice for the same release.
- Announce releases only after verified publication.

Use semantic versioning appropriate to the project.
Normally, compatible features receive MINOR bumps and fixes
receive PATCH bumps. Explicitly consider breaking changes,
especially for pre-1.0 versions.

Product versions are separate from API, package and
configuration schema versions.

## Changelog

Follow the existing [Changelog](../../../CHANGELOG.md) format.

Add the newest release at the top, after the introduction,
using a version and release date.

Describe the complete release, not individual commits or intermediate fixes.

Use relevant sections:

- **Added / Changed / Fixed:** Observable behavior, important
  technical changes and compatibility implications.
- **Verification and approval:** Actual review and testing
  outcomes, relevant evidence or references, and owner approval.
- **Known limitations:** Remaining restrictions, accepted
  risks and meaningful verification gaps.

Omit sections that do not apply.

Keep entries concise, factual and understandable without
reading the task plan.

Do not claim tests passed unless they were run and passed.
Distinguish checks of the final revision from checks of
earlier revisions. Record accepted verification exceptions
rather than silently presenting incomplete testing as PASS.
