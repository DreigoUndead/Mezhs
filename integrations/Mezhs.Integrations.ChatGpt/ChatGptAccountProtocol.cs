using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.ChatGpt;

internal readonly record struct ChatGptModelSelection(string Model, string? ThinkingEffort)
{
    private const string Separator = "::thinking-effort=";

    public static ChatGptModelSelection Parse(string? value)
    {
        var selected = string.IsNullOrWhiteSpace(value) ? "auto" : value.Trim();
        var marker = selected.LastIndexOf(Separator, StringComparison.Ordinal);
        return marker > 0 ? new(selected[..marker],
            string.IsNullOrWhiteSpace(selected[(marker + Separator.Length)..])
                ? null : selected[(marker + Separator.Length)..].Trim())
            : new(selected, null);
    }

    public static string Id(string model, string? thinkingEffort) =>
        string.IsNullOrWhiteSpace(thinkingEffort) ? model : model + Separator + thinkingEffort;
}

// Provider mappings and turn-local state. The generic account base executes the calls.
internal sealed class ChatGptAccountProtocol : BrowserTurnEndpoints
{
    private readonly ChatContext chat;
    private readonly PromptRequest request;
    private readonly bool isNew;
    private readonly string? projectId, workspace, accountMarker;
    private readonly ChatGptModelSelection selection;
    private readonly string sessionId = Guid.NewGuid().ToString();
    private readonly ChatGptExecution execution;
    private readonly ChatGptStreamState stream;
    private IReadOnlyList<ChatGptUploadedFile> uploads = [];
    private ChatGptConversationResult? final;

    internal ChatGptAccountProtocol(ChatContext chat, PromptRequest request, bool isNew,
        string? projectId, string? workspace, string? accountMarker)
    {
        this.chat = chat;
        this.request = request;
        this.isNew = isNew;
        this.projectId = projectId;
        this.workspace = workspace;
        this.accountMarker = accountMarker;
        selection = ChatGptModelSelection.Parse(request.Model);
        execution = new() {
            RequestedModel = selection.Model == "auto" ? null : selection.Model,
            RequestedThinkingEffort = selection.ThinkingEffort
        };
        stream = new(execution, Report, request.MessageId, isNew ? null : chat.ProviderId);
        Report(new("preparing", "Checking ChatGPT account session."));
    }

    private void Report(BrowserOperationProgress progress) =>
        chat.ReportActivity?.Invoke(new(progress.State, progress.Detail, progress.Analysis));

    public override string? PreferenceKey => selection.Model == "auto" ? null :
        ChatGptModelSelection.Id(selection.Model, selection.ThinkingEffort);

    public override BrowserCall<JsonElement>? Preference
    {
        get
        {
            if (selection.Model == "auto") return null;
            Report(new("preparing", "Applying ChatGPT model selection."));
            return new(new(HttpMethod.Patch, "/backend-api/settings/user_last_used_model_config?model_slug=" +
                Uri.EscapeDataString(selection.Model) + (selection.ThinkingEffort is null ? "" :
                    "&thinking_effort=" + Uri.EscapeDataString(selection.ThinkingEffort)), Interpret: _ => default,
                NativeArgs: accountMarker is null ? null : new { AccountMarker = accountMarker }));
        }
    }

    public override bool IsUnavailable(IntegrationHttpException error) =>
        error.StatusCode == HttpStatusCode.NotFound && error.ProviderCode == "conversation_inaccessible";

    public override async Task UploadAsync(BrowserHttpExecutor http, CancellationToken token)
    {
        Report(new("preparing", "Uploading files to ChatGPT."));
        uploads = await ChatGptAccountFiles.UploadAsync(http, request.Files, token);
    }

    public override BrowserCall<JsonElement>? Initialize => !isNew || projectId is null ? null : new(
        new(HttpMethod.Post, "/backend-api/conversation/init", Accept: "*/*", NativeHook: "chatgptWeb",
            NativeArgs: new { ClientSessionId = sessionId }),
        new JsonObject {
            ["gizmo_id"] = projectId, ["requested_default_model"] = null, ["conversation_id"] = null,
            ["timezone"] = Timezone(), ["timezone_offset_min"] = OffsetMinutes(), ["conversation_origin"] = null
        });

    public override BrowserCall<PromptResult> Send
    {
        get
        {
            if (!Guid.TryParse(request.MessageId, out _))
                throw new InvalidOperationException("ChatGPT request requires a persisted UUID message id.");
            var payload = BuildPayload(chat, request, isNew, projectId, selection, uploads);
            Report(new("preparing", "Preparing ChatGPT turn and security requirements."));
            return new(new(HttpMethod.Post, "/backend-api/f/conversation", HttpResultFormat.ServerSentEvents,
                NativeHook: "chatgptTurn", NativeArgs: new { ClientSessionId = sessionId, Prepare = BuildPreparePayload(payload) }), payload);
        }
    }

    public override void ObserveEvent(string data) => stream.OnEvent(data);
    private string? ConversationId => isNew ? stream.ConversationId : chat.ProviderId;
    public override HttpEndpoint<object, JsonElement>? Conversation => string.IsNullOrEmpty(ConversationId)
        ? null : new(HttpMethod.Get, ConversationPath(ConversationId));
    public override bool PollConversation => false;
    public override bool RecoverOpenStream => true;
    public override long StreamProgressVersion => stream.ProgressVersion;
    public override int PollIntervalMs => 15000;
    // This is a lack-of-progress limit, not a total generation timeout.
    public override int InactivityTimeoutMs => 30 * 60 * 1000;

    public override PromptResult? CompleteStream() =>
        projectId is null && stream.TryGetReply() is { } reply ? MapReply(reply) : null;

    public override (PromptResult? Result, bool Active, string? ProgressKey) ObserveConversation(JsonElement value)
    {
        var observation = ObserveConversation(value, openStream: false);
        return (observation.Select?.Invoke(), observation.Active, observation.ProgressKey);
    }

    public override (Func<PromptResult>? Select, bool Active, string? ProgressKey) ObserveConversation(
        JsonElement value, bool openStream)
    {
        var observation = ChatGptConversationState.Inspect(
            value, request.MessageId, ConversationId, execution, openStream);
        var select = observation.Select;
        return (select is null ? null : () => MapReply(select()), observation.Active, observation.ProgressKey);
    }

    private PromptResult MapReply(ChatGptConversationResult reply)
    {
        final = reply;
        Report(new("completed", execution.CompletionDetail(), reply.Analysis));
        return new PromptResult(reply.Text, reply.ParentMessageId, reply.Model ?? request.Model ?? "default",
            ConversationId, [], reply.ParentMessageId, "https://chatgpt.com/c/"+ Uri.EscapeDataString(ConversationId!));
    }

    public override async Task<PromptResult> DownloadAsync(BrowserHttpExecutor http, PromptResult result,
        CancellationToken token)
    {
        var reply = final ?? throw new InvalidOperationException("ChatGPT did not return a final response.");
        IReadOnlyList<IntegrationOutputFile> artifacts = [];
        if (reply.Files.Count > 0 || reply.SandboxPaths.Count > 0)
        {
            Report(new("retrieving", "Downloading ChatGPT response attachments."));
            artifacts = await ChatGptAccountFiles.DownloadAsync(http, reply.Files, ConversationId!,
                reply.ParentMessageId, reply.SandboxPaths, Report, token);
        }
        if (projectId is not null && !string.Equals(reply.ProjectId, projectId, StringComparison.Ordinal))
            throw new InvalidOperationException($"ChatGPT created the chat outside project '{workspace}'.");
        if (string.IsNullOrWhiteSpace(reply.ParentMessageId))
            throw new InvalidOperationException("ChatGPT did not return the final assistant message id.");
        return result with { Files = artifacts };
    }

    internal static string ConversationPath(string id) =>
        "/backend-api/conversation/" + Uri.EscapeDataString(id);

    private static JsonObject BuildPayload(ChatContext chat, PromptRequest request, bool isNew,
        string? projectId, ChatGptModelSelection selection, IReadOnlyList<ChatGptUploadedFile> uploaded)
    {
        var parts = new JsonArray();
        var attachments = new JsonArray();
        foreach (var file in uploaded)
        {
            if (file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                parts.Add(new JsonObject {
                    ["content_type"] = "image_asset_pointer",
                    ["asset_pointer"] = "file-service://" + file.Id,
                    ["size_bytes"] = file.Size,
                    ["width"] = file.Width,
                    ["height"] = file.Height
                });
            var attachment = new JsonObject {
                ["id"] = file.Id, ["name"] = file.Name,
                ["mimeType"] = file.ContentType, ["size"] = file.Size
            };
            if (file.Width is not null)
            {
                attachment["width"] = file.Width;
                attachment["height"] = file.Height;
            }
            attachments.Add(attachment);
        }
        parts.Add(request.Text);
        var metadata = new JsonObject {
            ["selected_sources"] = new JsonArray(),
            ["serialization_metadata"] = new JsonObject {
                ["custom_symbol_offsets"] = new JsonArray()
            },
            ["submission_mode"] = "manual_send"
        };
        if (attachments.Count > 0) metadata["attachments"] = attachments;

        var payload = new JsonObject {
            ["action"] = "next",
            ["messages"] = new JsonArray(new JsonObject {
                ["id"] = request.MessageId,
                ["author"] = new JsonObject { ["role"] = "user" },
                ["create_time"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d,
                ["content"] = new JsonObject {
                    ["content_type"] = uploaded.Any(f => f.ContentType.StartsWith("image/",
                        StringComparison.OrdinalIgnoreCase)) ? "multimodal_text" : "text",
                    ["parts"] = parts
                },
                ["metadata"] = metadata
            }),
            ["model"] = selection.Model,
            ["parent_message_id"] = isNew ? "client-created-root" : chat.RemoteParentMessageId,
            ["client_prepare_state"] = "success",
            ["timezone_offset_min"] = OffsetMinutes(),
            ["timezone"] = Timezone(),
            ["enable_message_followups"] = true,
            ["system_hints"] = new JsonArray(),
            ["supports_buffering"] = true,
            ["supported_encodings"] = new JsonArray("v1"),
            ["client_contextual_info"] = ClientContext(),
            ["paragen_cot_summary_display_override"] = "allow",
            ["force_parallel_switch"] = "auto",
            ["local_function_names"] = new JsonArray("local.continue_in_work")
        };
        if (!isNew) payload["conversation_id"] = chat.ProviderId;
        if (isNew)
            payload["conversation_mode"] = projectId is null
                ? new JsonObject { ["kind"] = "primary_assistant" }
                : new JsonObject { ["kind"] = "gizmo_interaction",
                    ["gizmo_id"] = projectId };
        if (selection.ThinkingEffort is not null)
            payload["thinking_effort"] = selection.ThinkingEffort;
        return payload;
    }

    private static JsonObject BuildPreparePayload(JsonObject payload)
    {
        var message = payload["messages"]?[0];
        var preparedParts = new JsonArray();
        foreach (var part in message?["content"]?["parts"]?.AsArray() ?? [])
            if (part is JsonValue value && value.TryGetValue<string>(out var text))
                preparedParts.Add(text);

        // Copy only fields shared by the two request schemas, not the entire send body.
        var result = new JsonObject();
        foreach (var key in new[] { "action", "parent_message_id", "model", "timezone_offset_min", "timezone",
            "system_hints", "supports_buffering", "supported_encodings", "client_contextual_info", "local_function_names" })
            result[key] = payload[key]?.DeepClone();
        foreach (var key in new[] { "conversation_id", "thinking_effort" })
            if (payload[key] is { } value) result[key] = value.DeepClone();
        result["conversation_mode"] = payload["conversation_mode"]?.DeepClone() ??
            new JsonObject { ["kind"] = "primary_assistant" };
        result["client_prepare_state"] = "none";
        result["client_prepare_dispatch"] = "debounced";
        result["client_prepare_source"] = "composer_editor_state";
        result["partial_query"] = new JsonObject {
            ["id"] = message?["id"]?.DeepClone(),
            ["author"] = message?["author"]?.DeepClone(),
            ["content"] = new JsonObject { ["content_type"] = "text", ["parts"] = preparedParts }
        };
        return result;
    }

    private static JsonObject ClientContext() => new() {
        ["app_name"] = "chatgpt.com",
        ["has_web_push_capabilities"] = false,
        ["web_push_notification_permission"] = "default"
    };

    private static int OffsetMinutes() => -(int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;
    private static string Timezone()
    {
        var id = TimeZoneInfo.Local.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) ? iana : id;
    }
}
