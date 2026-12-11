# Reflection

Date: 2026-12-07

## Approval sequence

Implementation began before Plan Review and owner approval. A separate planning branch allowed the review to proceed while preserving the original candidate. The owner changed the design to require separate error and warning boxes. Independent Plan Review, live Testing, and Code Review covered the revised design.

Cause: The feature request was treated as approval to implement. The development session could proceed before the owner gave the required approval.

Recommendation: Require verified owner approval of the specification and design revision before a managed workflow starts Development. Check the same approval evidence at merge.

## Cross-host verification

The owner's question about previously executed commands exposed an interaction between Core replay and Agent recovery when Core Web targets Agent API. This interaction was outside the live tests and is recorded in the release notes.

Cause: The reviews followed the two Web interfaces separately and missed the shared Core route into Agent recovery.

Recommendation: When a change uses a Core route, review the path through both API hosts and include relevant shared-host scenarios in verification.

## Interrupted release

The automatic approval review limit interrupted publication of the first local candidate. Another task took version `0.13.0` and remote `main` advanced to `0.14.0` before this task resumed. Checking the remote refs prevented a duplicate release number. The approved patch was integrated and verified again on the current main revision.

Recommendation: When resuming an interrupted release, check the feature branch, remote main and exact release tag before reusing local release metadata.
