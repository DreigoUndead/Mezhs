# MEŽS Isolated Instance

## Responsibility

Run MEŽS independently inside the task workspace.

## Isolation

Use the task workspace, workspace-local configuration,
storage and browser profiles.

## Execution

Run only the application components required by the task.

If Electron dependencies are missing or outdated:

```sh
npm install --prefix electron
```

If the required build is missing or outdated:

```sh
dotnet build <project> -c Release
```

If application startup is required:

- Reuse an existing task-owned instance when suitable.
- Prepare local configuration if missing or unsuitable.
- Select available loopback ports for new instances.
- Start the required applications.
- Verify that they are ready.

Restart affected applications after relevant changes.

## Cleanup

Stop task-owned applications when no longer needed.
Preserve workspace authentication.
