# Changes

### 2026-12-07 — 3 — PlanReview

Execution: Unknown

- Remove the proposed storage environment assignment from Shell because ExecutorRunner already sets the active storage path for child processes.
- Remove Timeout from ExecutionContext because resolved ShellParameters own the effective timeout and attachment staging does not use it.

### 2026-12-07 — 3 — PlanReview

Execution: Unknown

- Reject the previous review result after owner feedback because SH-specific parameter resolution belongs to the SH function.
- Forward the existing generic string parameter dictionary without adding attribute-kind metadata or a second map.
- Use the existing normalized parameter values; do not add SH-specific attribute-form rules.
- Keep parameter resolution, validation, execution and selection in Shell; remove proposed separate SH helper classes.
- Give command functions access to the active policy through the execution context and keep Interpreter responsible for admission, order and dispatch.
- Preserve the existing UI projection and tag-associated command behavior; do not add a new UI component or execution framework.
- Retain both earlier corrections and all functional requirements; request independent PlanReview because the logical design changed.

### 2026-12-07 — 4 — PlanReview

Execution: exec_21720c6286e541a49bd5d1f5c6172c83

- Remove AgentRecovery.md from the architecture files to modify because it preserves historical design material; use current AgentRuntime and Executor contracts instead.
- Clarify that whole-batch prevalidation covers structure and policy, while SH-specific parameters are validated at each sequential execution slot; a later invalid parameter does not undo or replay earlier commands.

### 2026-12-07 — 5 — PlanReview

Execution: exec_c139786c18c340929c41cab579e312b1

- Remove the per-command parameter permission flag and Registry rejection. The existing normalized parameter dictionary is generic transport for every registered command.
- Keep parameter interpretation with each command handler. Shell validates this task's SH parameters; ATTACH ignores its dictionary and DONE remains a completion marker.
- Clarify the specification and design without changing the SH feature requirements, command authorization, structural validation or command behavior.

### 2026-12-07 — 6 — PlanReview

Execution: exec_0186d9209cfa41d78caac6fb97621aea

- Represent commands without parameters as null to preserve existing Command record equality tests.
- Generate Executor Get guidance from typeof(ExecutorApplication).Assembly.Location so the command works from the configured workspace.
- Pass only PolicyLimitsSettings to Shell and keep the full PolicyContext out of the shared command execution context.


### 2026-12-11 — 6 — PlanReview

Execution: exec_ce1b409abea64e8e8c1eda3ce7115e01

- Resume independent review at 554f5f24 and retain all prior requirements and review corrections.
- Migrate the four legacy task documents to .gotham/docs/changes/current/sh-command-parameters.
- Review the design against origin/main e9e45cb7dc610229f8f631ce18dd76ba753da578 and update the Executor project, namespace and documentation references.
- Preserve the current generic and gotham policy configuration and retain explicit DONE-required regression coverage.
- Test unsupported SH parameters at the SH handler boundary, not the generic parser.
- Clarify preview default fitting, retrieval after filtering, cancellation during selection and recovery with changed effective policy.
- Keep the existing command architecture and durable Executor interfaces. No application implementation was changed.
- Retain the independent automated and isolated live verification requirements.

### 2026-12-11 - 7 - Development

- Implemented generic normalized command parameter forwarding without command-specific permission flags.
- Implemented SH timeout overrides, policy defaults, bounded regex filtering and line abbreviation.
- Preserved full Executor records and supplied executable retrieval guidance without replaying commands.
- Updated architecture documentation and model instructions.
- Extended regression coverage and corrected test harness issues with standalone publish, Windows path serialization and scripted mock completion.
- Release build and all five related automated suites passed on Windows; independent live and Linux verification remain pending.

### 2026-12-11 — 8 — Testing

Execution: exec_b440bc514e84435aaadd76eb45db7809

- Independently verified candidate d0f1864d with a Windows Release build and six related automated suites.
- Verified actual Executor Get retrieval in an isolated application with a scripted provider and inherited output selection defaults.
- Owner approved the Windows verification results and accepted the unverified real-provider and Linux scenarios in execution exec_c9ee8020b5a8493ba57d6ebca8cf4219.
- No functional requirements, technical design or application code changed.
