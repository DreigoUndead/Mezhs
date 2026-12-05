# Design

## Baseline

Inspected the `cite-ui-support` branch at `7b55b3977a7f25c67fb272b83d1dabe4c1f7c5f7`.

The semantic CodeGraph contains 359 files and 1,024 file edges. It reports no parser-degraded files.

The graph and source confirm this path:

```text
ChatGPT stream or conversation recovery
  -> ChatGptConversationState.CreateReply
  -> ChatGptIntegration
  -> PromptResult
  -> MessageService
  -> StoredMessage / ChatStore
  -> MessageProjection
  -> RichDocumentParser
  -> RichDocumentView / registered Cite.tsx
```

The current implementation has these facts:

- `ChatGptStreamState.TryGetReply` and `ChatGptConversationState.Inspect` both call `ChatGptConversationState.CreateReply`.
- `CreateReply` receives the selected visible final assistant message. It currently returns text, model, files and analysis. It does not retain `metadata.search_result_groups`.
- `ChatGptStreamReply.Apply` accepts a complete `metadata` object or one direct metadata child such as `metadata/search_result_groups`. A deeper metadata patch is rejected and makes the existing send flow use its existing conversation recovery read.
- `PromptResult` has no generic data field.
- `StoredMessage` is serialized as one JSON value in the existing SQLite message row. It has no data field.
- `MessageProjection` parses completed assistant text without provider data.
- The `Cite` tag is already registered with `ref` and `refs` attributes. It has no parameter handler. Its TSX component displays only an unavailable-source indicator.
- The current attribute reader supports bounded literal arrays, but it accepts them only when the parsed value is an object. It therefore rejects the required `refs={[...]}` form.
- `RichDocumentView` already passes registered element attributes to the component as `data-mezhs-*` props. The generated registry already contains `Cite.tsx`.

## Structural changes

Line numbers are anchors in the inspected branch. Development must re-check them before editing.

### 1. Retain native source metadata in the existing result

**File:** `integrations/Mezhs.Integrations.ChatGpt/ChatGptConversationState.cs`

- Modify `ChatGptConversationResult` to add optional `JsonElement? Data = null`.
- Update the existing `CreateReply` method to include bounded native source records from the selected assistant and its tool ancestors in the supplied current-turn message list. Do not traverse the conversation again.
- Retain the native `metadata.search_result_groups` arrays in `Data.search_result_groups`. Append the native groups from eligible messages without transforming their contents or reference IDs. Preserve duplicates and malformed entries. Do not include other metadata keys. Inspect the retained groups for unrelated sensitive fields before exposing them through the API. Escalate if the raw groups cannot be exposed safely.
- The supplied recovery list is ordered from the current node toward the request. Start source collection at the selected assistant in that list. Include only that assistant and subsequent tool-role ancestors in the list. Exclude descendants of the selected assistant, other assistant messages, user messages, previous turns and unrelated branches. Keep existing file and reply selection behavior.
- Retain malformed records and duplicates without inspecting Cite references. Bound the complete data to 128 entries across all retained groups and 32 KiB of UTF-8 JSON, including malformed entries in the count. Return no data if either bound is exceeded; do not keep a partial list. Return an independent JSON element that does not depend on the lifetime of the input document. Do not persist unrelated metadata.

Evidence from authenticated GET executions 13245 and 13258 established that native `ref_id` is an object containing `turn_index`, `ref_type` and `ref_index`. Two of five verified references existed only in current-turn tool metadata. Empty titles also occur. The earlier final-assistant-only string-ID design did not match this evidence.

**File:** `integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs`

- Add optional `JsonElement? Data = null` to `ChatGptSendResponse`.
- Forward `ChatGptConversationResult.Data` in the existing response construction.

**File:** `integrations/Mezhs.Integrations.ChatGpt/ChatGptIntegration.cs`

- Forward `ChatGptSendResponse.Data` in the existing `PromptResult` construction.

**File:** `src/Mezhs.Integration.Abstractions/IntegrationRuntimeModels.cs`

- Add optional `JsonElement? Data = null` as the final parameter of `PromptResult`.

Do not add an extractor abstraction, provider-side Cite resolution, a provider request, a capture path or a conversation traversal. Keep existing stream admission and recovery behavior. The stream shortcut already rejects turns with observed tool use. The normal recovery path already supplies the current-turn message list.

### 2. Persist data with the original message

**File:** `src/Mezhs.Api/Models/ApiModels.cs`

- Modify `StoredMessage` near line 32. Add optional `JsonElement? Data`, defaulting to null.

**File:** `src/Mezhs.Api/Services/MessageService.cs`

- Modify the completed reply creation near line 309. Set `Data = result.Data?.Clone()`.

The clone detaches the JSON value from any provider-owned document. Do not add a table, file, cache or second store.

The existing `ChatStore` JSON serialization will persist this property in the current message row. Old rows without `Data` will deserialize with null. No SQL schema migration is required.

**File:** `src/Mezhs.Api.Contracts/ApiContracts.cs`

- Add optional `JsonElement? Data = null` as the final parameter of `ApiMessage` and `ApiChatHistoryMessage`.
- The existing `MessageProjection.To<T>` maps matching StoredMessage properties. Do not change MessageProjection.

### 3. Forward native message data to the existing component

**File:** `src/Mezhs.Agent.Api/Models/AgentModels.cs`

- Add optional `JsonElement? Data = null` to the existing Agent chat message record.

**File:** `src/Mezhs.Agent.Api/Models/AgentApiMapper.cs`

- Forward `message.Data` in the existing chat message construction.

**File:** `src/Mezhs.Web.Lib/src/providers/contracts.ts`

- Add `data?: unknown` to ChatMessage.

**File:** `src/Mezhs.Agent.Web/src/App.tsx`

- Add `data?: unknown` to AgentChatMessage.
- Forward `data: message.data` in `toSharedMessage`.

**File:** `src/Mezhs.Web.Lib/src/ChatSurface.tsx`

- Include data in the existing ChatSurfaceMessage Pick.
- Pass `data={message.data}` to MarkdownContent.

**File:** `src/Mezhs.Web.Lib/src/MezhsChatApp.tsx`

- Pass `data={message.data}` to MarkdownContent.

**File:** `src/Mezhs.Web.Lib/src/RichMessageDataContext.ts` (new)

- Export `RichMessageDataContext = createContext<unknown>(undefined)`. Use the same React context mechanism as RichActionContext. Do not combine data with action authority.

**File:** `src/Mezhs.Web.Lib/src/MarkdownContent.tsx`

- Add optional `data?: unknown` to the existing props.
- Wrap the existing RichDocumentView with `RichMessageDataContext.Provider` using the current message data. Supply undefined when absent. Leave the existing action context unchanged.

Do not change RichDocumentView, Registration, generated registry, command discovery or the rich document contract. Data is not a tag attribute. It must not be possible for model-authored attributes to replace it.

### 4. Admit existing literal syntax

**File:** `src/Mezhs.Api/RichUi/RichTagRegistry.cs`

- Add optional `IReadOnlySet<string>? LiteralArrayAttributes { get; init; }` to RichTagDefinition.
- Set it to refs for the existing Cite registration. Set Interactive to true. Keep only ref and refs as allowed attributes.

**File:** `src/Mezhs.Api/RichUi/RichDocumentParser.cs`

- Modify only TryParseAttributes. For an attribute registered in LiteralArrayAttributes, accept only an actual bounded literal array expression using the existing SafeLiteralReader. Reject quoted json: strings, bare attributes and non-array expressions for that attribute. Serialize with the existing json: encoding and retain the existing attribute size limit. Do not enable top-level arrays for other attributes.
- Keep Parse, DispatchTag and ProcessContent unchanged. Do not add metadata to the parser.

### 5. Resolve and render in Cite

**File:** `src/Mezhs.Web.Lib/src/rich-elements/Cite.tsx`

- Modify the existing `Cite(props: RichProps)` component. Keep its existing registration. Read the current message data with `useContext(RichMessageDataContext)`.
- Read the validated ref attribute or decode the literal refs array using the existing json: encoding. Do not parse raw markup.
- Read native `search_result_groups[].entries[]` from the opaque message data. Check the runtime types before use. Read `ref_id`, `url` and `title` from each entry. Construct canonical IDs as `turn` + `ref_id.turn_index` + `ref_id.ref_type` + `ref_id.ref_index`. Require nonnegative safe integer indices and a nonempty lowercase ASCII alphabetic ref_type. Match IDs exactly without trimming or case conversion.
- Preserve reference order and duplicates. Resolve each requested item independently. A non-string item, missing ID, conflicting record or malformed matching record produces an unavailable slot. Identical duplicate records may resolve. Both ref and refs, or an empty request, produce one unavailable indicator. Check attribute presence independently of its value, so an empty `ref` cannot hide the simultaneous presence of `refs`.
- Accept IDs up to 128 characters, titles up to 512 characters and URLs up to 2048 characters. Use the validated URL host if a title is empty or missing. Reject malformed titles. Require an absolute HTTP or HTTPS URL with an explicit `://` delimiter and a nonempty authority before parsing. Reject credentials, whitespace, backslashes and control characters. Do not repair malformed URLs or accept a missing authority that the browser URL parser repairs (for example `https:///example.com`).
- Render title as React text and use the validated URL as href with target blank and rel noopener noreferrer. Never use model-authored URLs or titles. Use the existing unavailable indicator for invalid or missing data.
- Keep resolution local to this component. Do not add a shared resolver, provider adapter, new component registry or server-side parameter handler.

**File:** `src/Mezhs.Web.Lib/src/markdown.css`

- Extend existing citation styles for inline source links and unavailable slots.

## Logical flow

```text
Stream path:
  selected final assistant message
    -> CreateReply
    -> retain bounded native source metadata

Recovery path:
  current_node ancestry
    -> selected final assistant message
    -> CreateReply
    -> retain bounded native source metadata

Both paths:
  -> ChatGptConversationResult.Data
  -> ChatGptSendResponse.Data
  -> PromptResult.Data
  -> StoredMessage.Data
  -> existing SQLite JSON row

On every message projection:
  StoredMessage.Content -> existing RichDocumentParser.Parse
  StoredMessage.Data -> existing API message projection
  API message -> Web or Agent Web -> MarkdownContent
  MarkdownContent -> RichMessageDataContext
  Existing registered Cite.tsx -> native reference matching -> links or unavailable slots
```

Both paths retain available source metadata in the existing `CreateReply` method. Recovery can also retain tool-ancestor records from its existing message list. The stream path can return without a conversation GET. The recovery path uses the existing GET. Tests must prove equal data for equivalent stream-eligible and successful recovery fixtures with the same selected assistant evidence. Test tool-ancestor evidence separately through the existing recovery path.

Live testing must establish source coverage and parity for applicable existing paths. A normal tool-using reply can already select recovery; do not change path selection to force stream testing. If the complete stream omits the evidence while conversation recovery contains it, this design cannot add a second request to recover it. Stop and escalate that finding. Do not weaken the source guarantee.

## Security and behavior constraints

- Only selected-turn provider evidence can create a link.
- A model can provide reference IDs, but it cannot provide a destination or title.
- Core transport, storage and Web message mappings forward opaque data without interpretation. Only Cite.tsx interprets native citation records.
- Unknown IDs, malformed data, unsafe URLs and conflicting records produce unavailable slots.
- Reference order and duplicate references are preserved.
- Only bounded selected-turn native source metadata is returned to the frontend. Do not expose unrelated provider metadata.
- Resolved presentation parameters are not persisted.
- No additional provider request, new store, SQL migration or parser architecture is introduced.
- Existing `Cite` fallback behavior remains when data is absent.

## Verification design

**Provider protocol — `tests/chatgpt-account-protocol-flow.ps1`**

Extend `TestStreamReply` and the successful recovery fixtures in this script with equivalent selected-assistant `search_result_groups/entries` evidence. Compare the native source data from a successful stream-eligible turn and successful recovery of the equivalent reply. Keep `TestSingleRecoveryRead` as a failure-path test. Separately test successful recovery with a tool-only ancestor reference and decoy records from a descendant of the selected reply, another turn, another branch, and hidden/non-final assistant messages. Verify native tuples, empty titles, conflicting records, malformed records and both data bounds. Assert zero conversation GETs for a successful stream shortcut, one existing GET for recovery, and one prompt submission per case.

**Persistence and projection — `tests/Mezhs.ChatStore.TestApp/Program.cs`**

Verify that `StoredMessage.Data` survives SQLite save and reload. Verify that old JSON without the field still loads. Verify both message detail and chat history return the same unmodified data from the stored message. Verify Agent message mapping preserves the data.

**Server parser — `tests/Mezhs.RichUi.TestApp/Program.cs`**

Cover quoted ref and literal refs arrays. Verify literal-array admission is limited to the registered attribute. Test quoted json: strings, bare refs, non-array refs expressions, attribute limits, arbitrary URL/title rejection and nested interactive links. Keep existing parser and Agent command containment tests.

**Frontend — `tests/rich-model-ui-rendering.test.cjs`**

Verify native tuple matching, exact case, order and duplicates, mixed array items, malformed and conflicting records, individual validation limits, missing titles, unsafe URLs (including browser-repaired missing authorities), missing data and one unavailable slot per failed reference. Verify simultaneous `ref` and `refs` attributes are rejected even when one is empty. Verify message context isolation across adjacent messages and re-renders with missing data. Verify model-authored attributes cannot replace message data. Verify Web and Agent Web forwarding.

**Live application**

Verify the same ChatGPT source links in Web and Agent Web. Reload the message and verify the links remain available without a provider request. Verify the stream and recovery paths against the actual selected-turn provider payload.

## Change summary

- 19 production files: 18 modified and 1 new.
- 4 planned test file updates.
- 3 architecture/reference file updates.
- No new server-side handler, service, store, endpoint or provider request.

New contracts:

1. Optional JSON Data on the provider results, StoredMessage and existing API message contracts.
2. Optional opaque data on existing frontend message types and MarkdownContent.
3. One message-scoped React context for data, separate from action authority.
4. LiteralArrayAttributes on the existing tag registration.

The native search_result_groups structure is retained. No normalized source schema or separate resolver abstraction is introduced.

Documentation updates before finalization:

- `.docs/architecture/integrations.md`: document the optional generic `PromptResult.Data` contract and provider extraction boundary.
- `.docs/architecture/core.md`: document `StoredMessage.Data` persistence and projection behavior.
- `.docs/reference/supported-rich-ui.md`: document resolved Cite links and the unavailable fallback.
