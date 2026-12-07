# MEŽS Testing

## Responsibility

Define isolated MEŽS test environments.

## Isolation

When live tests require running a separate MEŽS instance:

- Use a temporary worktree at the revision being tested.
- Use separate API and web ports, storage and databases.
- Use separate Electron browser profiles.
- Start with explicit test configuration paths, without
  changing the owner's active configuration.
- Follow [MEŽS Credentials](Credentials.md) for authenticated access.
- Stop test processes and remove temporary resources
  afterward.

Never run the test instance against the owner's active
application storage or browser profile.
