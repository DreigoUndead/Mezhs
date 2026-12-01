# MEŽS

## Responsibility

Define MEŽS-specific execution procedures and environment constraints.

## Agent creation

If a new agent is required, create it through the local MEŽS Agent API.
Do not ask the owner to start it.

1. Read the Agent API address from `agent.yaml`
   (`server.listen`).
2. Get the current execution's `policyId` using
   `GET /v1/executions/{executionId}`.
3. Call `POST /v1/executions` with:

   ```json
   {
     "policyId": "<current-policy>",
     "input": "<next-role-prompt>"
   }
   ```

   Omit `chatId` to create a fresh chat.
4. Verify the returned execution ID using
   `GET /v1/executions/{executionId}`.

If creation fails or its outcome is uncertain, inspect
the server state before retrying.

Use a manual handoff only when direct creation is unavailable.

## Execution history

Separate agent starts have separate execution and correlation IDs.
Use the same task identity in handoffs.
If a task spans agents, record the relevant execution IDs in its task record.
For Reflection, use recorded IDs and available execution and chat history.
Do not assume a correlation ID links separately created agents.

At an owner confirmation gate, finish the assigned execution according to its completion policy.

## Isolated live testing

Follow [MEŽS Testing](mezhs-testing.md) when you run isolated live tests.

## Release reference documentation

During Deploy, update `docs/agent-tools.md` and
`docs/supported-rich-ui.md` when their documented behavior
changed. Base the updates on the final implementation,
not planned or unmerged behavior.
