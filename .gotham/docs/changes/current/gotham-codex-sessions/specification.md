# Resumable standalone Gotham Console sessions

## What

Allow a standalone Gotham run to reconnect to a pending YAML instruction after its terminal closes. A saved session ID works both in the zero-argument console and in command mode.

## Why

Codex can drive the interactive console from a terminal, but the original interactive run used a session ID that it never displayed. Reopening Gotham started a fresh run. The old command wrapper also returned exit code zero for rejected requests.

## Where

`Mezhs.Console.Gotham` owns invocation, prompt formatting, and the SQLite workflow store. The shared `Mezhs.Console` framework already converts command exceptions into nonzero exit codes.

## Documentation

- [Console framework](../../../architecture/ConsoleFramework.md)
- [Automated verification](../../../routine/Testing.md)
- [Gotham Console README](../../../../../src/Mezhs.Console.Gotham/README.md)

## Requirements

- Keep the YAML path as the first input for a new zero-argument session. Accept a saved ID at the same prompt and display a new session's ID.
- Allow command-mode operations to target an explicit ID. An explicit resume defaults to the current prompt and can request the previous full output.
- Preserve implicit MEŽS context selection in this order: chat, parent execution, execution. Preserve the existing standalone directory fallback and the full output of an implicit resume.
- Reject invalid command requests with a nonzero exit code while preserving any pending prompt. An accepted `Do` outcome can report failure and still complete the command successfully.
- Bind an interactive answer to the pending instruction that the terminal displayed. If another process advances the session first, reject the stale answer and display the current prompt.
- Document the interactive session-ID workflow as standalone use outside MEŽS. Reflection is waived for this task.

## Risks

Changing implicit session keys could disconnect existing MEŽS work. Compact output can omit information emitted before a prompt. The previous output must remain available when the prompt relies on that context. A terminal can hold an outdated prompt while a second process operates on the same session ID. An answer to the outdated prompt must leave the current instruction pending.

## Acceptance criteria

- Open Gotham with no arguments, reach a `Do` step, close the process, and resume the same prompt from a different directory by ID. Test interactive and command-mode resume.
- Start two runs in the same directory and verify that answering one leaves the other pending. Verify existing `Execute`, `StepBack`, and restart cancellation can target the explicit session.
- Open a session interactively at the first of two numbered questions. Answer the first question from a second process so the session advances. Send the original terminal's response and verify the second question remains pending there and in the store until it is displayed and answered.
- Verify that invalid paths, options, or missing `Do` results fail with a nonzero exit code. Verify that a valid `Do` failure is accepted and leaves the expected prompt.
- Use records written by the previous binary to verify the MEŽS context order and the standalone directory fallback. Run the interpreter checks and complete the live Research path.

The implementation already on the task branch is a draft candidate. Owner plan and code approvals are pending.
