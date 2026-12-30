// MEŽS public API V1 — agreed route and contract sketch; not a runnable controller.
// Supersedes the original v2 controller proposal. MEŽS Agent reuses these endpoints
// with its own conversation database; Agent-specific routes are reviewed separately.
//
// API rules:
// 1. Reference independent resources by ID, not embedded resource copies.
// 2. Return only data relevant to the requested resource/operation.
// 3. Prefer additional requests over unconditional over-fetching; batch only for a real use case.
// 4. Endpoint hierarchy represents ownership, not association.
// 5. One canonical endpoint path per resource.
// 6. Do not duplicate route IDs in request bodies.
// 7. Every endpoint has a justified use case; don't expose generic lists just because a table exists.
// 8. Cross-resource search and aggregation are explicit operations, added when needed.
// 9. Paginate potentially unbounded collections.
// 10. Do not expose provider-private state, credentials, local paths or database schemas.
//
// Routes (all paths below are relative to /v1 unless stated otherwise):
// GET    /conversations                           -> Page<Conversation> (connectionId?, cursor?, limit?)
// POST   /conversations                           -> SendResult (CreateRequest; creates and sends)
// GET    /conversations/{id}                      -> Conversation
// PATCH  /conversations/{id}                      -> Conversation (UpdateConversationRequest)
// DELETE /conversations/{id}                      -> no content
// DELETE /conversations                           -> deleted ids (DeleteConversationsRequest)
// POST   /conversations/{id}/stop                 -> no content
// GET    /conversations/{id}/turns                 -> Page<Turn> (cursor?, limit?)
// POST   /conversations/{id}/turns                 -> SendResult (SendRequest)
// GET    /conversations/{id}/turns/{turnId}        -> Turn
// POST   /conversations/{id}/turns/{turnId}/replay -> SendResult
// GET    /connections                             -> Connection[]
// GET    /connections/{id}/models                 -> Model[]
// POST   /connections/{id}/login                  -> LoginResult
// GET    /categories                              -> Category[]
// POST   /categories                              -> Category (CreateCategoryRequest)
// PUT    /categories/{id}                         -> Category (UpdateCategoryRequest)
// DELETE /categories/{id}                         -> no content
// POST   /files                                   -> File (multipart; existing upload flow)
// GET    /files/{id}                              -> File
// GET    /files/{id}/content                       -> bytes (download?)
// GET    /integration-requests                    -> Page<IntegrationRequestEntry> (scoped; see below)
// GET    /health (not /v1)                        -> { status: "ok" }
//
// No /turns or /files global list. A file can be uploaded before the conversation exists.
// No explicit empty-conversation creation, browser manipulation or diagnostics routes.
//
// Create(request) => Send(new conversation id, request, initial category).
// Replay(conversationId, turnId) => Send(conversationId, original request, replay metadata).
// Send(conversationId, request) is the ONLY execution path. It allocates a fresh turn ID,
// resolves file refs and model into IntegrationRequest, loads history from ConversationDb,
// obtains the integration for the requested connection, and starts the synchronous Send on
// an externally owned worker. The API returns the IDs without waiting for provider completion.
// ConnectionId and ModelId are mandatory. No client-supplied new turn ID or provider state.
// Resolve model IDs without adding a provider catalog call per send.
// Category metadata is only applied at creation; replay preserves its source turn reference.
//
// GET turn reads an accepted in-memory snapshot while running, durable state otherwise.
// Respond updates live state; ConversationDb persists one row per turn, not each fragment.
// StatusChange detaches response handling and removes/disposes an instance once !IsAlive.
// Ready, Running and Completed are alive. Stop invokes Stop on the current instance (if any).
// Connection switch naturally creates a new integration and replays relevant history.
// No default concurrent-send policy; provider-specific behavior when needed.
// Inactivity timeout outside scope. IntegrationBase does not own threads.
// Snapshot publication and disposal must not accidentally affect a replacement instance.
//
// Patch and bulk deletion preserve existing semantics. There is no separate API for
// integration Create/Load or Electron sessions. Do not add a generic expand, query, or search
// facility until a use case exists. Do not add compatibility aliases for chat/message.
//
// The file upload currently accepts connectionId. Removing it (checking provider file
// support on Send instead) is a proposal, not an accepted change; preserve it for now.
// Existing rich UI, activity information, file references and category metadata survive.
// These are public contract shapes, distinct from provider-specific stored models.
//
// Network history: the feature transport log has TEXT Id, ContextId, CorrelationId,
// Source, Method, Url, Status, StatusCode, timing and content/capture metadata.
// ContextId = ConversationId; CorrelationId = TurnId. Connection lookup is possible via
// the associated turn. Connection-only requests (login/models) need a correlation decision;
// do not create a duplicate log or add provider assumptions to the generic transport.
// Require an explicit conversationId or connectionId as current API does. Cursor is opaque.
// Only safe/redacted public summary fields are exposed; the rest of the mapping is pending
// validation (including asset filtering and any existing history display requirements).

using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Mezhs.Integrations;
using Mezhs.Api.Contracts.RichUi;

namespace Mezhs.Api.Contracts;

public record SendRequest
{
    public required string ConnectionId { get; init; }
    public required string ModelId { get; init; }
    public string Message { get; init; } = "";
    public string? Instructions { get; init; }
    public IReadOnlyList<string> FileIds { get; init; } = [];
    public IReadOnlyList<IntegrationTool> Tools { get; init; } = [];
    public IReadOnlyList<IntegrationToolResult> ToolResults { get; init; } = [];
    public string Origin { get; init; } = "human";
}

public record CreateRequest : SendRequest
{
    // CategoryId describes where to create; it is not the conversation's parent.
    public string? CategoryId { get; init; }
}

public record SendResult(Guid ConversationId, Guid TurnId);

public record Conversation(
    Guid Id,
    string ConnectionId,
    Guid? LastTurnId,
    string? Title,
    string? CategoryId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt
);

public record UpdateConversationRequest(string? Title = null, string? CategoryId = null);
public record DeleteConversationsRequest(IReadOnlyList<Guid> ConversationIds);
public record DeleteConversationsResult(IReadOnlyList<Guid> ConversationIds);

public record Turn(
    Guid Id,
    Guid ConversationId,
    Guid? ParentTurnId,
    Guid? ReplayOfTurnId,
    SendRequest Request,
    string Message,
    IReadOnlyList<string> FileIds,
    IntegrationBase.eStatus Status,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    JsonObject? Data,
    string? Activity = null,
    string? ActivityDetail = null,
    DateTimeOffset? ActivityAt = null,
    IReadOnlyList<TurnActivity>? ActivityHistory = null,
    RichDocument? Document = null
);

public record TurnActivity(string State, string? Detail, DateTimeOffset At);

public record Connection(
    string Id,
    string Name,
    string Integration,
    bool RequiresLogin,
    bool AllowFiles,
    string? DefaultModelId,
    string? Workspace
);

public record Model(string Id, string Name);
public record LoginResult(string ConnectionId, string Status);

public enum FileSource { User, Assistant }
public record File(
    string Id,
    string Name,
    string ContentType,
    long Size,
    FileSource Source,
    DateTimeOffset CreatedAt
);

public record Category(string Id, string Name, string Color, DateTimeOffset CreatedAt);
public record CreateCategoryRequest(string Name);
public record UpdateCategoryRequest(string Name);
public record Page<T>(IReadOnlyList<T> Items, string? NextCursor);

// Draft projection of existing NetworkDb data, not a second storage model.
// Validate against UI request history and generic transport correlation before implementation.
public record IntegrationRequestEntry(
    string Id,
    Guid? ConversationId,
    Guid? TurnId,
    string? ConnectionId,
    string Source,
    string Method,
    string Route,
    DateTimeOffset StartedAt,
    long? DurationMs,
    int? StatusCode,
    string Status,
    string? MediaType,
    string? RequestSummary,
    string? ResponseSummary
);
