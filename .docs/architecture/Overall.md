# MEŽS architecture

MEŽS is a self-hosted multi-provider chat application
with an optional policy-controlled Agent host.

## Component map

- Core — API composition, chat and persistence.
- Agent — Policy, admission, reasoning and recovery.
- Executor — Durable execution and host process ownership.
- Integrations — Provider contracts, browser transport and streaming.
- Web — Shared and Agent-specific web interfaces.
- Security — Trust boundaries and security invariants.
- Events and domain tools — External event sources and domain-tool design.

## Hosting

- Core API — Standalone Core host.
- Agent API — Core host with in-process policy and execution services.
- Executor — Independent host for durable process execution.
