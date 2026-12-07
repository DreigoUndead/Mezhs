# Changes

### 2026-12-07 — 3 — PlanReview

Execution: Unknown

- Extend the existing conversation observation contract instead of adding a parallel recovery contract.
- Reuse the existing operation identity and abort infrastructure. Separate local retirement from provider stop and context destruction.
- Keep the recovery lifecycle in shared HTTP orchestration and provider evidence interpretation in the provider.
- Bound recovery reads and retirement cleanup. Preserve cancellation and protocol-error guarantees during completion races.
- Owner selected option B: proceed on the source-level defect without first proving incident causality; preserve strict completion-evidence and regression-test requirements.
- Owner approved the revised design and authorized Development.
