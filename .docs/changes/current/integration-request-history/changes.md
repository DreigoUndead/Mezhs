# Changes

### Planning and design

- Requested: General outbound request and response history with an Agent Web view. Reuse existing message, activity, and execution records instead of copying their contents.
- Evidence: Eleven offline prepare response cases showed that six different responses produce the same conduit exception. The current coercion lets a number or an object reach submission. Invalid JSON and an absent HTTP 204 body produce distinct failures. Nineteen existing focused tests passed.
- Review finding: The browser progress field keeps only the latest update. Use sequenced request observations on the existing browser operation instead. The request owner must be bound to the turn before dispatch, because different chats share an Electron session.
- Review finding: A log above the typed C# call would miss the nested ChatGPT prepare and could show a conversation request that did not reach fetch. Observe the actual HTTP dispatch and annotate response validation at the provider.
- Independent Plan Review: Limit the first implementation to the active Electron adapter. Bind both connection and turn identity before dispatch. Preserve the HTTP status when body consumption or validation fails. Deduplicate observations with a durable request key and recover interrupted rows on restart. Reuse an existing message reference in the panel.
- Native experiment: After the Agent API restart, a 60-second trace observed 17 backend events and no matching prepare or conversation POSTs. This does not establish how many calls the website makes when sending a turn.
- Pending: Owner approval of the history scope, storage fields, and UI placement before development.
