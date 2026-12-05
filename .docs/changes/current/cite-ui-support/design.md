# Design

## Baseline

Inspected the `cite-ui-support` branch at `7b55b3977a7f25c67fb272b83d1dabe4c1f7c5f7`.

The semantic CodeGraph contains 359 files and 1,024 file edges. It reports no parser-degraded files.

The graph and source confirm this path:

```text
Integration result (optional native Data)
  -> PromptResult
  -> MessageService
  -> StoredMessage / ChatStore
  -> MessageProjection
  -> RichDocumentParser
  -> RichDocumentView / registered Cite.tsx
```

The current implementation has these facts:

- Existing providers need not supply source data. Provider-specific extraction is outside this task.
- `PromptResult` has no generic data field.
- `StoredMessage` is serialized as one JSON value in the existing SQLite message row. It has no data field.
- `MessageProjection` parses completed assistant text without provider data.
- The `Cite` tag is already registered with `ref` and `refs` attributes. It has no parameter handler. Its TSX component displays only an unavailable-source indicator.
- The current attribute reader supports bounded literal arrays, but it accepts them only when the parsed value is an object. It therefore rejects the required `refs={[...]}` form.
- `RichDocumentView` already passes registered element attributes to the component as `data-mezhs-*` props. The generated registry already contains `Cite.tsx`.

## Structural changes

Line numbers are anchors in the inspected branch. Development must re-check them before editing.

### 1. Add optional data to the existing integration result

**File:** `src/Mezhs.Integration.Abstractions/IntegrationRuntimeModels.cs`

- Add optional `JsonElement? Data = null` as the final parameter of `PromptResult`.
- Existing provider implementations remain unchanged. Data is optional. No provider extraction, additional request, capture, or recovery change is required.

For fixture data, use the native `search_result_groups[].entries[]` format, with `ref_id` containing `turn_index`, `ref_type`, and `ref_index`, plus `url` and `title`. This format was observed in authenticated GET executions 13245 and 13258. A future producer must supply only bounded relevant evidence from the selected turn; raw metadata safety and stream/recovery parity are deferred to that producer's task.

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
Integration result (optional Data):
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

Verify the shared path using representative fixture data and the existing no-data provider behavior. Do not change any provider implementation or require live provider source extraction.

## Security and behavior constraints

- Only evidence supplied in the current message's Data can create a link. The future producer must enforce selected-turn provenance.
- A model can provide reference IDs, but it cannot provide a destination or title.
- Core transport, storage and Web message mappings forward opaque data without interpretation. Only Cite.tsx interprets native citation records.
- Unknown IDs, malformed data, unsafe URLs and conflicting records produce unavailable slots.
- Reference order and duplicate references are preserved.
- Future producers must supply bounded, relevant native source metadata without unrelated or sensitive fields. The shared path forwards opaque message data and does not implement provider extraction.
- Resolved presentation parameters are not persisted.
- No additional provider request, new store, SQL migration or parser architecture is introduced.
- Existing `Cite` fallback behavior remains when data is absent.

## Verification design

**Persistence and projection — `tests/Mezhs.ChatStore.TestApp/Program.cs`**

Verify optional `PromptResult.Data` transport to the completed message using a test integration or existing fixture mechanism. Verify that `StoredMessage.Data` survives SQLite save and reload. Verify that old JSON without the field still loads. Verify both message detail and chat history return the same unmodified data from the stored message. Verify Agent message mapping preserves the data.

**Server parser — `tests/Mezhs.RichUi.TestApp/Program.cs`**

Cover quoted ref and literal refs arrays. Verify literal-array admission is limited to the registered attribute. Test quoted json: strings, bare refs, non-array refs expressions, attribute limits, arbitrary URL/title rejection and nested interactive links. Keep existing parser and Agent command containment tests.

**Frontend — `tests/rich-model-ui-rendering.test.cjs`**

Verify native tuple matching, exact case, order and duplicates, mixed array items, malformed and conflicting records, individual validation limits, missing titles, unsafe URLs (including browser-repaired missing authorities), missing data and one unavailable slot per failed reference. Verify simultaneous `ref` and `refs` attributes are rejected even when one is empty. Verify message context isolation across adjacent messages and re-renders with missing data. Verify model-authored attributes cannot replace message data. Verify Web and Agent Web forwarding.

**Live application**

Verify source links in Web and Agent Web using isolated fixture-backed messages with matching native Data. Reload and verify the links remain available without a provider request. Verify existing no-data messages render the fallback. No live ChatGPT source extraction or stream/recovery parity test is required.

## Change summary

- 16 production files: 15 modified and 1 new. No provider implementation files.
- 3 planned test file updates.
- 3 architecture/reference file updates.
- No new server-side handler, service, store, endpoint or provider request.

New contracts:

1. Optional JSON Data on PromptResult, StoredMessage and existing API message contracts.
2. Optional opaque data on existing frontend message types and MarkdownContent.
3. One message-scoped React context for data, separate from action authority.
4. LiteralArrayAttributes on the existing tag registration.

The native search_result_groups structure is retained. No normalized source schema or separate resolver abstraction is introduced.

Documentation updates before finalization:

- `.docs/architecture/integrations.md`: document the optional generic `PromptResult.Data` contract and producer responsibility.
- `.docs/architecture/core.md`: document `StoredMessage.Data` persistence and projection behavior.
- `.docs/reference/supported-rich-ui.md`: document resolved Cite links and the unavailable fallback.
