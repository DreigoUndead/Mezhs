# MEŽS project instructions

- Use [architecture overview](../.docs/architecture/overview.md) to identify relevant subsystem documents. Read only documentation required for the task.
- Use [Codegraph](../.agents/codegraph/) to find code relationships and assess impact.
- GitHub Actions maintains the generated Codegraph.
  Do not generate, inspect changes to, or verify the generated graph.
  In a merge conflict, retain the target branch version of the graph.
- Read the [documentation index](../.docs/index.md) for current specifications and operational procedures.
- Preserve accepted task requirements and independent validation obligations in existing task records.
- When implementation changes, update affected architecture, current specifications and technical references. Keep one authoritative location for each contract; do not copy it into workflow instructions.
- Use [credentials](../.docs/routine/credentials.md) when a task needs authenticated access. Use [isolated instance](../.docs/routine/isolated-instance.md) when running a separate application instance.
- Before Finalization, update [Agent tools](../.docs/reference/agent-tools.md) and [Supported rich UI](../.docs/reference/supported-rich-ui.md) if documented behavior changed. Base updates on the candidate implementation.
- Use [release procedure](../.docs/routine/release.md) for every completed owner-approved implementation task, including workflow changes. Main is release-only, except for automated Codegraph updates.
- Persist Reflection in the integrated task directory on main. Do not apply reflection proposals without owner approval.
- Legacy task records retain their original format. When resuming a task from an outstanding branch, migrate its task directory to .docs/changes/current/ and retain accepted requirements and evidence. Establish the current Gotham artifacts needed by the assigned role before continuing.
