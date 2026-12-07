### #1 — Plan

Execution: `agent-model-turn-retry`

Created the planning branch from `433f57cd`. The owner requested Retry in Agent Web for a failed model turn after a successful command.

### #2 — Design

Execution: `agent-model-turn-retry`

Traced the failure to the ChatGPT account integration's exact-turn read after submission. Proposed an Agent action that reuses the failed request, recorded command output, and attachment IDs. The design distinguishes retrieval from a fresh provider submission.

### #3 — Plan Review

Execution: `agent_retry_plan_review`

Independent review identified gaps in exact reply matching, prior worker cleanup, and restart after partial response persistence. Updated the design with those checks. Scoped the first Agent Retry to read-only recovery of the submitted turn.

Independent follow-up review of `9043a961` confirmed the changes and found no remaining blocker. Owner approval is pending.
