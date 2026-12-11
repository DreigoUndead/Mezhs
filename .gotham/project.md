# MEŽS project instructions

- Use [Codegraph](../.agents/codegraph/) to find code relationships and assess impact.
  Query the graph and return only relevant results.
  Do not load the complete graph into the agent context.
  If Codegraph is unavailable or a query fails, use targeted source inspection instead.
  GitHub Actions generates and verifies the graph on all branches.
  Do not review generated graph changes.
  In a merge conflict, retain the target branch version of the graph.
  GitHub Actions may commit generated graph updates to main.
- Preserve accepted task requirements and independent validation obligations in existing task records.
- Use [credentials](docs/routine/Credentials.md) when a task needs authenticated access. Use [isolated instance](docs/routine/IsolatedInstance.md) when running a separate application instance.
- Create task branches from remote main. Integrate owner-approved tasks into the persistent feature branch, not main. Persist reflection on the integrated branch (feature).
- Never use main or feature as a task branch or remove either branch during task cleanup. Do not overwrite feature with main or with a task branch.
- Main is release-only, except for explicitly permitted automated updates. Release publication is separate from task finalization and requires explicit owner approval.
- Legacy task records retain their original format. When resuming a task from an outstanding branch, migrate its task directory to .gotham/docs/changes/current/ and retain accepted requirements and evidence. Establish the current Gotham artifacts needed by the assigned role before continuing.
