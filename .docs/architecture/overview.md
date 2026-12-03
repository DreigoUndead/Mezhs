# MEŽS architecture

MEŽS is a self-hosted multi-provider chat application with an optional policy-controlled Agent host. Core and Agent API are alternative hosts over one Core composition. Agent API adds policy and execution services in-process. Executor independently owns durable host process execution.

## Component map

| Area | Responsibility | Read when changing |
| --- | --- | --- |
| [Core](core.md) | API composition, chat and persistence | Core API, storage, host configuration |
| [Agent](agent.md) | Policy, admission, reasoning and recovery | Agent lifecycle or tools |
| [Executor](executor.md) | Durable execution and process ownership | Shell and process lifecycle |
| [Integrations](integrations.md) | Provider contracts, browser transport and streaming | Provider behavior or transport |
| [Web](web.md) | Shared and Agent-specific web interfaces | UI and rendering |
| [Security](security.md) | Trust boundaries and invariants | Credentials, policies and isolation |
| [Events and domain tools](events.md) | Event and domain-tool design record | External event sources, WhatsApp and logs |

See the [documentation index](../index.md) for current behavior specifications, operational procedures and reference material. Read only documents relevant to the task. Confirm implementation details against source before changing them.
