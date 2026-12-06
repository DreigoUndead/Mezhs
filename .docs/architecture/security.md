# Security boundaries

`Mezhs.Agent.Api` can execute policy-approved commands on the host operating system. That is an intentional capability boundary, not a sandbox.

Agent API defaults to loopback but can bind to a configured network address. The deployment environment must restrict access to trusted callers and provide authentication and authorization for remote access. The API has no built-in bearer-token authentication and can execute shell commands with the host user privileges. Agent Web remains loopback-only and may proxy only to a loopback Agent API.

Loopback does not make external event content trusted. A future WhatsApp/Jira/reminder listener may feed untrusted text into a local Agent. Policies for those sources must therefore expose only the capabilities they are intended to have; unrestricted `SH` still means the privileges of the account running MEŽS Agent. Prefer narrow structured tools or real OS isolation where an external source must not have host-shell authority.

Agent shell commands always run from the configured `workspace`. Caller-provided environment variables are denied unless the selected policy explicitly allows their names; `MEZHS_*` variables are reserved for runtime execution context.

See [credential procedures](../routine/credentials.md) and [isolated testing](../routine/isolated-instance.md).

## Security design record

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 36. Safety and Predictability

Agent execution should prefer boring, explicit behavior over clever implicit behavior.

Examples:

- malformed action block → error;
- nested action block → error;
- denied command → policy error;
- unmet DONE requirement → policy error;
- duplicate external event → ignored;
- simultaneous events for one serialized listener → queued;
- unknown CLI parameter → binding error with generated help.

The system should explain failures back to the agent whenever the agent has a reasonable chance of correcting them.

### 37. Avoid Building a Fake Shell Sandbox

Allow/deny command matching is policy enforcement, not a true security sandbox.

A model with unrestricted shell access effectively has the privileges of the account running MEŽS Agent.

MEŽS should not pretend that complicated blacklist logic can make arbitrary shell execution perfectly safe.

Sensitive capabilities should increasingly become explicit structured tools:

```text
whatsapp
jira
reminder
log
```

rather than relying on arbitrary shell scripting for everything.


## Executor security design

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 19. Shell Behavior

Executor becomes the single host shell mechanism used by Agent API.

The existing shell behavior should be moved/reused rather than duplicated.

On Windows this currently means using the configured host command processor (`ComSpec` / `cmd.exe`) with the existing UTF-8 handling.

On non-Windows, current behavior uses `/bin/sh`.

The migration should preserve tested shell semantics unless an intentional shell redesign is separately approved.

Executor should capture stdout and stderr and retain exit code.

The returned execution record should make those results available in a stable way suitable for both terminal use and Agent UI projection.

---

### 20. Policy Boundary

Executor does **not** enforce Agent policy.

Agent policy is an Agent API responsibility.

The required path is:

```text
model emits SH
      |
      v
Agent command interpreter
      |
      v
policy validates actual SH body
      |
      v
Mezhs.Executor Execute(...)
      |
      v
host shell
```

After migration, Agent API must not retain a second arbitrary direct `cmd.exe`, PowerShell or `/bin/sh` execution path.

This must be audited in code rather than treated as convention.

The invariant is:

> **There is one Agent path from an SH request to an OS shell, and policy validation occurs before Executor receives the approved command.**

A human directly invoking `Mezhs.Executor` from a terminal is not an Agent policy bypass. A human with OS permission can already run the host shell directly.

Agent policy constrains Agent capability; it is not a replacement for OS security.

Executor must not accept or trust fake values such as `policyApproved=true`.

---

### 21. Execution Context and Environment

MEŽS already propagates execution context through environment variables.

Executor should preserve this model.

Existing context includes values such as:

```text
MEZHS_EXECUTION_ID
MEZHS_PARENT_EXECUTION_ID
MEZHS_CHAT_ID
MEZHS_CORRELATION_ID
MEZHS_SOURCE
MEZHS_WORKSPACE
```

Agent execution may require additional durable correlation context such as the assistant message ID and executable command index so recovery can reconnect an SH block to its Executor row even if Agent API dies immediately after creation.

If new variables are needed, prefer explicit MEŽS-prefixed context variables rather than adding Agent-specific command-line parameters to `Execute`.

Executor should treat context values as execution metadata, not as business behavior.

After the Executor row receives its integer PK, the child execution environment should expose the current Executor execution ID through `MEZHS_EXECUTION_ID`.

Relevant inherited context must be persisted before detachment where it is required for:

- audit/history;
- restart;
- Agent recovery;
- downstream Console commands.

Do not casually dump every OS environment variable into human-facing logs. Environment may contain secrets.

Runtime storage is local sensitive state and must remain ignored by Git.

---
