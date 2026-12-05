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
- Retain only the native `ref_id`, `url` and `title` fields from `metadata.search_result_groups[].entries[]`. Store them in `Data.sources[]`. Preserve the native reference object and duplicate records. Do not resolve Cite IDs or normalize source references in the integration.
- Exclude messages outside the selected assistant ancestry and current turn. Exclude hidden and non-final assistant messages, user messages and unrelated branches.
- Retain malformed matching records so the resolver can reject conflicts. Keep the existing bounds of 128 records and 32 KiB of UTF-8 JSON. Return no data if a bound is exceeded. Do not persist unrelated metadata.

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

**File:** `src/Mezhs.Api/Services/MessageProjection.cs`

- Modify the `ApiMessage.Document` projection near lines 16–17. Pass `message.Data` to `RichDocumentParser.Parse`.
- Use the same path for `ApiChatHistoryMessage.Document`.

Do not add `Data` to either API message contract. The API returns the resolved rich document, not raw provider data. Projection computes presentation parameters each time. It does not persist them.

### 3. Add a registered server-side parameter handler

**File:** `src/Mezhs.Api/RichUi/RichTagRegistry.cs`

- Extend `RichTagDefinition` near line 26 with two optional init-only properties:

```csharp
IReadOnlySet<string>? LiteralArrayAttributes { get; init; }

Func<RichTagContent, JsonElement?, IReadOnlyDictionary<string, string>>?
    ParameterHandler { get; init; }
```

- Modify the existing `Cite` registration near line 134. Set `LiteralArrayAttributes` to only `refs`. Set `ParameterHandler` to `RichTagHandlers.ResolveCiteParameters`. Set the existing `Interactive` flag to true because Cite now renders links.
- Keep one `Cite` registration. Keep its allowed attributes limited to `ref` and `refs`.

The parameter handler is separate from `ProcessContent`. That callback collects host command candidates. It must keep its current behavior and authority.

**File:** `src/Mezhs.Api/RichUi/RichDocumentParser.cs`

- Modify `Parse` near line 36 to accept optional `JsonElement? data = null`.
- Modify `TryParseAttributes` near line 708. Permit a literal array only when the current registration lists that attribute in `LiteralArrayAttributes`. Keep the existing bounded `SafeLiteralReader`. Require an actual literal array expression for refs. Do not enable arrays for other tags.
- Modify `DispatchTag` near line 548 to return the registered parameter handler's output attributes. Keep the existing `ProcessContent` call.
- Use the returned attributes when creating the element node near line 465. Tags without a parameter handler keep their original attributes.
- Pass the data to the handler. Do not serialize the data itself into the rich document.

**File:** `src/Mezhs.Api/RichUi/RichTagHandlers.cs`

Add:

```csharp
internal static IReadOnlyDictionary<string, string> ResolveCiteParameters(
    RichTagContent content,
    JsonElement? data);
```

The handler reads either a quoted `ref` string or a literal `refs` string array. It resolves each item against the native reference tuple in `data.sources`. Construct the canonical reference ID from the non-negative integer turn_index, supported ref_type, and non-negative integer ref_index using invariant formatting. Match it exactly and ordinally. All citation interpretation belongs in this delegate.

Return one ordered slot for each requested item. Keep duplicate requested IDs. A slot contains only the resolved `title` and `url`, or null when it cannot be resolved.

Apply these rules:

- Do not trim, case-fold or otherwise change an ID before matching.
- Reject empty, oversized or malformed IDs.
- Use the source title when present and valid. For an empty or missing title, use the validated URL host. Reject malformed or oversized titles.
- Require an absolute HTTP or HTTPS URL within the size bound. Reject user information and control characters.
- Treat conflicting records for one ID as unavailable. Identical duplicate records may resolve to the same source.
- Treat a matching malformed record as a conflict. Do not let another valid record hide it.
- Resolve each requested ID independently. Keep an unavailable slot for a non-string array item. Treat simultaneous ref and refs as ambiguous and unavailable.
- If data is absent or invalid, return unavailable slots. Never use a URL or title from the tag attributes or message text.

Return the resolved slots as one bounded JSON string in the `citations` presentation attribute. Each slot is either an object with `title` and `url`, or null. Do not return raw provider data.

### 4. Render only resolved parameters

**File:** `src/Mezhs.Web.Lib/src/rich-elements/Cite.tsx`

- Replace the fixed unavailable indicator with rendering for `data-mezhs-citations`.
- Parse only the server-resolved slot array.
- Render a link only when both title and URL are valid. Use the title as link text. Use `target="_blank"` and `rel="noopener noreferrer"`.
- Render one unavailable indicator for every null or invalid slot.
- Keep the component inert when the resolved attribute is missing or invalid.

**File:** `src/Mezhs.Web.Lib/src/markdown.css`

- Extend the existing citation styles near line 100 for source links and unavailable slots.
- Keep citations inline and readable.

No change is required in `RichDocumentView.tsx` or `Registry.generated.ts`. The current registered-control path already forwards string attributes to the existing Cite component. No new TSX component or frontend provider parser is required.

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
  StoredMessage.Content + StoredMessage.Data
    -> RichDocumentParser.Parse
    -> registered Cite ParameterHandler
    -> exact ref_id matching
    -> resolved citations attribute
    -> existing RichDocumentView registry
    -> Cite.tsx links or unavailable slots
```

Both paths retain available source metadata in the existing `CreateReply` method. Recovery can also retain tool-ancestor records from its existing message list. The stream path can return without a conversation GET. The recovery path uses the existing GET. Tests must prove that both paths produce the same data for the same selected assistant message.

Live testing must establish source coverage and parity for applicable existing paths. A normal tool-using reply can already select recovery; do not change path selection to force stream testing. If the complete stream omits the evidence while conversation recovery contains it, this design cannot add a second request to recover it. Stop and escalate that finding. Do not weaken the source guarantee.

## Security and behavior constraints

- Only selected-turn provider evidence can create a link.
- A model can provide reference IDs, but it cannot provide a destination or title.
- Core handles only the generic `sources` data shape. It does not interpret ChatGPT metadata.
- Unknown IDs, malformed data, unsafe URLs and conflicting records produce unavailable slots.
- Reference order and duplicate references are preserved.
- Raw provider data is not returned to the frontend.
- Resolved presentation parameters are not persisted.
- No additional provider request, new store, SQL migration or parser architecture is introduced.
- Existing `Cite` fallback behavior remains when data is absent.

## Verification design

**Provider protocol — `tests/chatgpt-account-protocol-flow.ps1`**

Extend `TestStreamReply`, `TestSingleRecoveryRead` and `CompleteConversation` with the same `search_result_groups/entries` evidence. Assert equal native source data for the selected assistant in both paths. Assert that a complete stream still performs no conversation GET, recovery performs only its existing GET, and the prompt is submitted once. Include a tool-only reference, native tuple IDs, empty titles, conflicting records, and decoy source data from another turn or branch and hidden/non-final messages.

**Persistence and projection — `tests/Mezhs.ChatStore.TestApp/Program.cs`**

Verify that `StoredMessage.Data` survives SQLite save and reload. Verify that old JSON without the field still loads. Verify both message detail and chat history resolve the same Cite data from the stored message.

**Server parser — `tests/Mezhs.RichUi.TestApp/Program.cs`**

Cover quoted `ref`, literal `refs` arrays, order, duplicates, partial resolution, unknown IDs, malformed IDs and entries, exact-case matching, unsafe URLs, conflicting records and missing data. Verify that arbitrary URL/title attributes remain rejected and that Cite cannot create nested interactive links.

**Frontend — `tests/rich-model-ui-rendering.test.cjs`**

Verify title and URL output, order and duplicates, one unavailable slot per failed reference, safe link attributes, and no active link for invalid or model-authored destination data.

**Live application**

Verify the same ChatGPT source links in Web and Agent Web. Reload the message and verify the links remain available without a provider request. Verify the stream and recovery paths against the actual selected-turn provider payload.

## Change summary

- 12 production files.
- 4 test files.
- 3 architecture/reference files.
- 3 task record files, including this design.
- 18 planned production change points, plus 4 test updates and 3 documentation updates.

New contracts and abstractions:

1. Optional generic JSON `Data` on `PromptResult` and `StoredMessage`. This carries bounded provider evidence through the existing pipeline.
2. Optional `ParameterHandler` and `LiteralArrayAttributes` metadata on `RichTagDefinition`. This lets one registered tag resolve validated parameters without changing command handling or adding a second parser.
3. A generic `data.sources[]` envelope. It retains bounded native source fields without provider-side Cite interpretation.

No new service, store, API endpoint, frontend registry entry or provider request is required.

Documentation updates before finalization:

- `.docs/architecture/integrations.md`: document the optional generic `PromptResult.Data` contract and provider extraction boundary.
- `.docs/architecture/core.md`: document `StoredMessage.Data` persistence and projection behavior.
- `.docs/reference/supported-rich-ui.md`: document resolved Cite links and the unavailable fallback.
