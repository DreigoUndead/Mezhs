# Architecture principles

## Core design principles

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 1. Purpose

MEŽS should evolve from a chat interface into a **policy-controlled agent platform**.

The existing MEŽS functionality should remain usable independently. Agent functionality is an extension built around it, not a replacement for it.

The system should allow chats to:

- execute commands on the host machine;
- use purpose-built console applications;
- react to external events such as WhatsApp messages;
- create and process reminders and schedules;
- spawn other chats;
- maintain persistent logs and domain-specific memory;
- operate unattended when policy allows it;
- remain understandable and auditable when something goes wrong.

The long-term goal is not to build one giant intelligent application. It is to build a small orchestration layer around many simple, explicit tools.

### 2. Core Principle: Existing MEŽS Remains Generic

The existing MEŽS API, integrations and ordinary chat functionality should remain general-purpose.

Agent capabilities must not become a requirement for running normal MEŽS.

A user should still be able to run:

- the existing MEŽS API;
- the existing generic web interface;
- ChatGPT, Gemini, Grok or other integrations;

without installing or enabling shell execution, WhatsApp, reminders or other agent capabilities.

The agent system is an additional layer that consumes MEŽS.

### 17. Applications Own Capabilities, Chats Own Reasoning

Applications should generally remain simple and deterministic.

The LLM provides flexible reasoning.

For example, a logging application does not necessarily need C# logic saying:

> If yesterday's chicken egg count is missing, average yesterday and today.

Instead, it may return the rules associated with that log after performing an operation.

The chat can then reason about the rule and decide what additional commands are necessary.

This preserves an important distinction:

**Tools perform explicit operations.  
Agents interpret flexible rules and orchestrate tools.**

### 38. Small Tools, Powerful Orchestration

The system should favor small applications with narrow responsibilities.

Examples:

```text
WhatsApp
Reminder
LogText
LogSql
Jira
Files
MachineStatus
```

The agent provides intelligence by composing these tools.

This should make new capabilities easy to add without continuously expanding one central agent codebase.

### 40. End-State Mental Model

At the mature stage, MEŽS can be thought of as:

```text
                    Humans / External Systems
                              │
        ┌─────────────────────┼─────────────────────┐
        │                     │                     │
     WhatsApp              Scheduler              Jira
        │                     │                     │
        └─────────────── events / listeners ───────┘
                              │
                              ▼
                      MEŽS Agent Engine
                  policy + execution lifecycle
                              │
              ┌───────────────┼────────────────┐
              │               │                │
            MEŽS API       Shell Runner      Reminders
              │               │
              │               ▼
              │        Console Applications
              │
        AI integrations      ├─ WhatsApp
                             ├─ LogText
                             ├─ LogSql
                             ├─ Jira
                             └─ future tools
```

The Agent is not the place where every feature is implemented.

The Agent decides **what to do next**.

Policies decide **what it may do and when it may finish**.

Tools decide **how specific operations are performed**.

Events decide **when an agent should wake**.

Logs and databases remember **what actually happened**.

Execution context explains **why it happened**.

And MEŽS chat remains the reasoning interface connecting all of these pieces.

### 41. Guiding Principles

The architecture should continue to be judged against these principles:

1. **Existing MEŽS remains independently useful.**
2. **Agent functionality is additive.**
3. **Policies are configuration, not scattered special cases.**
4. **The model is never trusted to enforce its own permissions.**
5. **Actual execution history outranks model claims.**
6. **Tools remain small and explicit.**
7. **CLI interfaces should work naturally for humans and agents.**
8. **Execution context travels outside the command text.**
9. **External events must be idempotent.**
10. **A listener is serialized by default.**
11. **Agents wake for events rather than run forever.**
12. **Domain knowledge belongs beside domain data.**
13. **Plain-language rules are valid executable knowledge when interpreted by an agent.**
14. **Humans record reality; agents derive follow-up actions.**
15. **Important state must be inspectable and auditable.**
16. **Prefer deterministic failure over clever recovery.**
17. **Build reusable infrastructure only where repeated patterns actually exist.**
18. **Do not prematurely lock down abstractions we have not yet learned enough about.**

This manifesto describes the intended destination. Individual implementation details are expected to evolve as MEŽS is built.
