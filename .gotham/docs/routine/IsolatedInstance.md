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

## Windows startup and cleanup

The agent manages application startup, status polling and cleanup using the existing PowerShell scripts when live verification requires an isolated MEŽS instance. Use a process-scoped execution policy bypass when needed; do not change system policy. Preserve the instance identifier and clean up partially started instances as well as successful ones.

Run from the candidate repository. The branch must have a committed local
revision. The script starts a supervisor that creates a detached worktree,
installs Electron dependencies, builds Agent API and Agent Web in Release,
and starts both on separate loopback ports.

```powershell
$instance = .\.gotham\scripts\instance-start.ps1 <branch> | ConvertFrom-Json
while ($instance.state -eq 'Starting') {
    $instance = .\.gotham\scripts\instance-start.ps1 -InstanceId $instance.instanceId | ConvertFrom-Json
}
```

Replace `<branch>` with the local task branch name. Ensure the candidate revision is committed, the tracked changes are clean and the revision matches the intended test candidate before startup. Each status call waits
up to 60 seconds by default; use `-WaitSeconds 0` for an immediate status.
Startup reports failure if the supervisor exits or startup exceeds 30 minutes.
A Ready result contains the exact revision, worktree, storage, API and Web
URLs, and log directory. Verify the exact candidate revision and runtime endpoints.
Ready verifies host health, not provider login. If startup fails, clean up only
the identified instance using the cleanup script.

The supervisor owns a Windows Job Object with kill-on-close. The job
contains the launched hosts and their descendants. If the job cannot be
established, startup fails before creating the worktree.

The explicit candidate configuration uses fresh storage and browser profiles.
Do not automatically copy or link the owner's credentials or active profiles.
When authenticated access is required, follow [Credentials](Credentials.md)
and verify real provider operations.

After any code correction, make sure the tested instance represents the corrected
candidate; rebuild or restart when necessary. Inspect startup or test evidence
before removing the instance. Use the
returned identifier to stop its verified supervisor, remove the detached
worktree and delete only its temporary directory:

```powershell
.\.gotham\scripts\instance-cleanup.ps1 $instance.instanceId
```

Cleanup returns Removed on success and is safe to repeat after successful
removal. If cleanup cannot establish ownership, it stops without guessing
which processes or directories to remove.

Run `tests/isolated-instance.ps1 -Branch <branch>` on Windows to exercise
startup, health, revision identity, junction-safe cleanup, and repeat cleanup.
This smoke test does not establish provider authentication.
