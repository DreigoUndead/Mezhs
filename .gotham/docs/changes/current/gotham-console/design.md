# Design

- Program exposes generic command and interactive interfaces over WorkflowStore.
- WorkflowAction parses one instruction model. WorkflowEngine advances frames/blocks; both Ask and Execute use the same assignment operation as Set.
- WorkflowState holds execution-wide global variables, frame-local variables and frame-scoped outcome handlers. A variable record distinguishes assigned null from unassigned state.
- WorkflowFiles uses YamlDotNet, standard .NET path/URI resolution and reverse ordered file candidates. Native validators establish accessible directories.
- WorkflowStore atomically persists current state, pre-instruction checkpoints and append-only results in SQLite. Separate tables avoid interpreting incompatible legacy state. Restart preserves historical results. StepBack truncates forward checkpoints, never result history.
- An external Execute adds a frame with the suspended prompt. Return restores it. A failed Execute may invoke a handler once and then explicitly retry; a failed Do remains at its instruction.
- The interpreter does not know project, environment, task, role, branch or workspace variable names.

The shared workflow explicitly establishes information through variables/*.yaml; no automatic resource provisioning.
Plan establishes the task, assigned-role entry recovers task context, and Roles/Run provides a
single scoped task-handler parent. Finalization returns its integrated branch before generic cleanup;
Reflection uses its own detached worktree so shared checkouts are not switched.
The project overrides own credential links, isolated runtime setup and release publication.

Review decisions: preserve Arguments and Return because existing scoped calls use them;
keep generic recovery inline in init; keep task-specific documentation and commits in Escalate;
do not add Task.yaml or automatic variable resolvers. Use existing runtime PowerShell scripts only
through agent Do instructions.

Verification: interpreter regression scenarios cover state/variable semantics, nested calls,
handler scope, failed execution, validation, precedence, StepBack and restart. Full path exploration
is intentionally out of scope.
