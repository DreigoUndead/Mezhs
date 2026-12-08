# Changes

### 2026-12-07 — 3 — PlanReview

Execution: Unknown

- Extend the existing conversation observation contract instead of adding a parallel recovery contract.
- Reuse the existing operation identity and abort infrastructure. Separate local retirement from provider stop and context destruction.
- Keep the recovery lifecycle in shared HTTP orchestration and provider evidence interpretation in the provider.
- Bound recovery reads and retirement cleanup. Preserve cancellation and protocol-error guarantees during completion races.
- Owner selected option B: proceed on the source-level defect without first proving incident causality; preserve strict completion-evidence and regression-test requirements.
- Owner approved the revised design and authorized Development.

### 2026-12-07 — 4 — Development

Execution: Unknown

- Implemented open-stream observation, exact-turn selection and operation-local retirement on the operating branch.
- Executed Joker and corrected identified duplication, cleanup failure handling and progress detection.
- Owner selected option A: use GitHub Actions for automated verification because the current workspace cannot run .NET or PowerShell.
- Opened draft pull request #79 for verification only. Do not merge before required approvals.
- Added the ChatGPT protocol regression script to the existing Windows CI verification job.
- Previous reported local test passes lack execution evidence. Treat them as unverified. Required automated verification is not complete.
