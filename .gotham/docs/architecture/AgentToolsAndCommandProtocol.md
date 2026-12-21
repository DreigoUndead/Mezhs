# Agent tools and command protocol

## Responsibility

Describe tool availability, command syntax and runtime protocol.

MEŽS Agent exposes a small built-in command protocol. The **active policy** determines which commands are allowed. MEŽS console applications are already built and available in the MEŽS environment. Other software and connected tools depend on the current host and available integrations; do not assume third-party tools or providers are installed.

## Executable Agent commands

- **`SH` (shell):** Write `<SH>shell text</SH>` anywhere in a message. The first matching `</SH>` ends the opaque body; line breaks are optional and any whitespace inside is part of the command. MEŽS passes that text directly to the host shell identified in the Agent prompt (for example, `cmd.exe` on Windows). Multiple blocks run in order. Observe the returned execution ID, exit code and output before reporting success. Each command uses the policy-configured timeout by default; optional SH parameters may override it. For detached children, redirect their output away from MEŽS.
- **`ATTACH` (files):** Write `<ATTACH>file paths</ATTACH>` anywhere in a message. Its body is parsed as file paths by the attachment interpreter; the delimiters need no special line placement. The runtime stages those files for the next ordinary Agent message; staging alone does not send a message.
- **`DONE` (completion marker):** If the active policy requires explicit completion, write `<DONE>` anywhere; it has no body and must remain the final Agent command. Completion constraints (such as required successful shell evidence) are checked independently. Do not claim completion before required command results are available.

### SH parameters

Optional attributes use the shared normalized string parameter dictionary. For SH, names are case-sensitive. Plain SH remains valid.

| Parameter | Built-in default | Meaning |
| --- | --- | --- |
| timeout | 60 | Positive integer seconds; overrides commandTimeoutSeconds |
| limit | 0 | Maximum selected line count before abbreviation; zero disables abbreviation |
| limitStart | 10 | Initial preview lines |
| limitEnd | 10 | Final preview lines |
| regex | None | Culture-invariant line filter; empty disables an inherited filter |

Policy limits commandOutputLimit, commandOutputLimitStart, commandOutputLimitEnd and commandOutputRegex override the built-in output defaults. Explicit SH attributes override policy defaults. The shipped generic and Gotham policies use a 120-second timeout. Generic abbreviates above 1,000 lines to the first and last 10. Gotham abbreviates above 150 lines to the first 10 and last 30. Numeric values are decimal integers; output counts may be zero. Filtering precedes abbreviation. If selected lines exceed a nonzero limit, retain nonoverlapping initial and final previews. Implicit preview defaults fit within the limit; incompatible explicit counts are rejected. Regex patterns are limited to 2048 characters, 100 ms per match and a one-second evaluation budget checked between matches. A regex evaluation timeout returns the original output and a warning.

An unsupported or invalid SH parameter fails that command without launching it. Earlier completed actions are not undone or replayed. Structural and policy validation still covers the entire batch before any action. Parameters are transported generically; ATTACH and DONE do not interpret them.

Filtered and abbreviated line counts are separate result metadata. Executor retains complete captured output, status, exit code and error. Use the supplied Get invocation (with limit zero and an empty regex) to retrieve the recorded result without rerunning the original command. The Agent passes the complete selected output to the integration.

These tags are a structured protocol, not HTML. Paired tags match independently of line placement; an unclosed opener is ordinary text. Registered Agent commands are eligible at document root **or as direct children of an `escape` that is itself at document root**. Other nesting—including a nested `escape`, SVG, raw editors, malformed or unknown paired UI wrappers—keeps commands inert. A root-level `escape` renders its non-command content as muted literal text and omits only eligible command spans from that display. Complete commands in ordinary Markdown (including code fences) remain actionable at document root. Avoid putting complete command examples directly inside a root `escape`: they can execute. Registry, policy and whole-batch validation still apply.

## Host and connected tools

Executor registers built or installed sibling `Mezhs.Console.*` executable directories in the child shell PATH. Libraries without an app host are excluded. The same relative output path is used for each project in development; installed applications use sibling project-named directories. Discovery starts from the Executor runtime location, not the Agent workspace. Existing command names and the inherited PATH are preserved.

- **MEŽS applications:** Invoke installed applications directly via allowed `SH` commands (for example, `Gotham Help`, `Gotham Start`, `Gotham Resume`). Use `Help` to discover commands. Do not search for or compile MEŽS source projects to run these tools. If a tool invocation fails, report the actual error.
- **Other CLI tools:** Execute tools present on the host via allowed `SH` commands. Inspect availability and usage with the appropriate help command (for example, `git --help`, `dotnet --help`, or `node --help`), rather than assuming installation or command syntax. The prompt identifies the host operating system and shell.
- **Connected tools:** External integrations, including a GitHub connector, may be available in some Agent sessions. Use the tool exposed by the session for supported actions; do not assume it is present. For tool selection, follow [Agent Reference](../../../AGENTS.md).
- **Agent handoff:** Follow the handoff instructions supplied by Gotham for the MEŽS environment.
- **Rich replies:** See [supported rich UI](SupportedRichUi.md) for bounded Markdown, layout, SVG and interaction syntax. Unsupported model-supplied markup or JavaScript is not executable.

See [Agent runtime behavior](AgentRuntime.md) and [architecture](Overall.md) for policy and execution ownership. Respect the commands allowed by the current Agent policy and keep execution evidence auditable.

## Request history

Open **Request history** beside **Execution history** in an Agent chat. The panel loads on demand. Use **This chat** for requests linked to persisted messages and **This connection** for all captured requests on the selected provider connection. Page assets are captured and can be shown with **Include page assets**. The panel reports known capture gaps. See the [provider request history contract](IntegrationRuntime.md#provider-request-history) for field ownership and capture scope.
