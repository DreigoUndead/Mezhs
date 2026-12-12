using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.ChatGpt;

internal static class ChatGptJson
{
    public static JsonElement Get(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object &&
        value.TryGetProperty(name, out var property) ? property : default;

    public static string? String(JsonElement value, params string[] names)
    {
        foreach (var name in names)
        {
            var item = Get(value, name);
            if (item.ValueKind == JsonValueKind.String &&
                item.GetString() is { Length: > 0 } text)
                return text.Trim();
        }
        return null;
    }

    public static double? Number(JsonElement value, string name)
    {
        var item = Get(value, name);
        if (item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var number))
            return double.IsFinite(number) ? number : null;
        if (item.ValueKind == JsonValueKind.String &&
            double.TryParse(item.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) &&
            double.IsFinite(parsed))
            return parsed;
        return null;
    }

    public static bool True(JsonElement value, string name) =>
        Get(value, name).ValueKind == JsonValueKind.True;

    public static IEnumerable<JsonElement> Children(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) yield return item;
        if (value.ValueKind == JsonValueKind.Object)
            foreach (var property in value.EnumerateObject()) yield return property.Value;
    }

    public static string? MessageText(JsonElement message)
    {
        var parts = Get(Get(message, "content"), "parts");
        if (parts.ValueKind != JsonValueKind.Array) return null;
        var text = string.Join("\n", parts.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}

internal sealed class ChatGptExecution
{
    public string? RequestedModel { get; set; }
    public string? RequestedThinkingEffort { get; set; }
    public string? Model { get; set; }
    public string? ThinkingEffort { get; set; }
    public double? ReasoningStart { get; set; }
    public double? ReasoningEnd { get; set; }
    public bool ReasoningObserved { get; set; }
    public List<string> Tools { get; } = [];

    public void AddTool(string? tool)
    {
        if (string.IsNullOrWhiteSpace(tool)) return;
        var value = tool.Trim();
        if (!Tools.Contains(value, StringComparer.Ordinal)) Tools.Add(value);
    }

    public void ObserveMetadata(JsonElement metadata, bool includeModel = true)
    {
        var model = ChatGptJson.String(metadata, "resolved_model_slug", "model_slug");
        if (includeModel)
        {
            if (model is not null) Model ??= model;
            ThinkingEffort ??= ChatGptJson.String(metadata, "thinking_effort");
        }
        var start = ChatGptJson.Number(metadata, "reasoning_start_time");
        var end = ChatGptJson.Number(metadata, "reasoning_end_time");
        if (ChatGptJson.String(metadata, "reasoning_status") is not null || start is not null || end is not null)
            ReasoningObserved = true;
        if (start is not null) ReasoningStart = ReasoningStart is null
            ? start : Math.Min(ReasoningStart.Value, start.Value);
        if (end is not null) ReasoningEnd = ReasoningEnd is null
            ? end : Math.Max(ReasoningEnd.Value, end.Value);
    }

    public void ObserveMessage(JsonElement message)
    {
        var author = ChatGptJson.Get(message, "author");
        var role = ChatGptJson.String(author, "role")?.ToLowerInvariant();
        var metadata = ChatGptJson.Get(message, "metadata");
        var recipient = ChatGptJson.String(message, "recipient");
        if (role == "assistant" && !string.IsNullOrWhiteSpace(recipient) &&
            !string.Equals(recipient, "all", StringComparison.OrdinalIgnoreCase))
            AddTool(recipient);
        if (role == "tool") AddTool(ChatGptJson.String(author, "name"));
        if (ChatGptJson.Get(metadata, "tool_invoked").ValueKind != JsonValueKind.False)
            AddTool(ChatGptJson.String(metadata, "tool_name"));
        if (role == "assistant")
        {
            ObserveMetadata(metadata, !ChatGptJson.True(metadata, "is_visually_hidden_from_conversation") &&
                ChatGptJson.Number(message, "weight") != 0);
            if (ChatGptJson.String(ChatGptJson.Get(message, "content"), "content_type") ==
                "reasoning_recap") ReasoningObserved = true;
        }
    }

    public void ObserveStream(JsonElement frame)
    {
        ObserveEnvelope(frame);
        ObserveEnvelope(ChatGptJson.Get(frame, "v"));
    }

    private void ObserveEnvelope(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return;
        ObserveMessage(value);
        if (ChatGptJson.Get(value, "author").ValueKind != JsonValueKind.Object)
            ObserveMetadata(ChatGptJson.Get(value, "metadata"));
        ObserveMessage(ChatGptJson.Get(value, "message"));
    }

    public void MergeFinal(ChatGptExecution other)
    {
        // Final conversation state is authoritative for the served model/effort.
        if (other.Model is not null) { Model = other.Model; ThinkingEffort = other.ThinkingEffort; }
        else ThinkingEffort ??= other.ThinkingEffort;
        ReasoningObserved |= other.ReasoningObserved;
        if (other.ReasoningStart is not null) ReasoningStart = ReasoningStart is null
            ? other.ReasoningStart : Math.Min(ReasoningStart.Value, other.ReasoningStart.Value);
        if (other.ReasoningEnd is not null) ReasoningEnd = ReasoningEnd is null
            ? other.ReasoningEnd : Math.Max(ReasoningEnd.Value, other.ReasoningEnd.Value);
        foreach (var tool in other.Tools) AddTool(tool);
    }

    public string CompletionDetail()
    {
        var facts = new List<string>();
        if (Model is not null) facts.Add("served model " + Model);
        if (RequestedModel is not null && Model is not null && RequestedModel != Model)
            facts.Add("requested model " + RequestedModel);
        if (ThinkingEffort is not null) facts.Add("effort " + ThinkingEffort);
        else if (RequestedThinkingEffort is not null)
            facts.Add("requested effort " + RequestedThinkingEffort + ", not confirmed by provider");
        if (ReasoningStart is not null && ReasoningEnd >= ReasoningStart)
            facts.Add("reasoning " + (ReasoningEnd.Value - ReasoningStart.Value).ToString(
                "F1", System.Globalization.CultureInfo.InvariantCulture) + "s");
        else if (ReasoningObserved) facts.Add("reasoning observed");
        if (Tools.Count > 0) facts.Add("tools " + string.Join(", ", Tools));
        return facts.Count == 0
            ? "Model response received."
            : "Model response received (" + string.Join(", ", facts) + ").";
    }
}

internal sealed class ChatGptStreamState(
    ChatGptExecution execution, Action<BrowserOperationProgress>? progress,
    string requestMessageId, string? expectedConversationId)
{
    public string? ConversationId { get; private set; }
    private readonly ChatGptStreamReply _reply = new(requestMessageId);
    private bool _thinking;
    private bool _responding;
    private bool _streamComplete;

    public void OnEvent(string data)
    {
        if (string.IsNullOrWhiteSpace(data)) return;
        if (data == "[DONE]") { _streamComplete = true; return; }
        JsonDocument document;
        try { document = JsonDocument.Parse(data); }
        catch (JsonException)
        {
            throw new BrowserStreamProtocolException(
                "ChatGPT stream contained malformed JSON in an ordered event.");
        }
        using (document)
        {
        var value = document.RootElement;
        if (ChatGptJson.String(value, "type") == "message_stream_complete") _streamComplete = true;
        if (ConversationId is null) ConversationId = FindConversationId(value);
        _reply.Observe(value);
        execution.ObserveStream(value);
        if (ChatGptJson.String(value, "type") != "message_marker") return;
        switch (ChatGptJson.String(value, "marker"))
        {
            case "cot_token" when !_thinking:
                _thinking = true;
                execution.ReasoningObserved = true;
                progress?.Invoke(new("thinking", "ChatGPT reported reasoning activity."));
                break;
            case "final_channel_token" when !_responding:
                _responding = true;
                progress?.Invoke(new("responding", "ChatGPT is generating the visible response."));
                break;
        }
        }
    }

    public ChatGptConversationResult? TryGetReply(out string? recoveryReason)
    {
        if (ConversationId is null)
            throw new BrowserStreamProtocolException("ChatGPT stream did not provide a conversation ID.");
        if (expectedConversationId is not null && ConversationId != expectedConversationId)
            throw new BrowserStreamProtocolException("ChatGPT stream returned an unexpected conversation ID.");

        var message = _reply.Complete(_streamComplete, out recoveryReason);
        if (message.ValueKind != JsonValueKind.Object)
            return null;

        var final = new ChatGptExecution();
        final.ObserveMessage(message);
        execution.MergeFinal(final);
        // Tool artifacts may exist on other turn nodes; retain reconciliation
        // until their streamed representation has been verified.
        if (execution.Tools.Count > 0)
        {
            recoveryReason = "tool artifacts require reconciliation";
            return null;
        }
        var project = ChatGptJson.String(ChatGptJson.Get(message, "metadata"), "gizmo_id");
        return ChatGptConversationState.CreateReply(message, [message], project, execution);
    }

    private static string? FindConversationId(JsonElement value)
    {
        var id = ChatGptJson.String(value, "conversation_id");
        if (id is not null) return id;
        foreach (var child in ChatGptJson.Children(value))
            if (child.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                if (FindConversationId(child) is { } found) return found;
        return null;
    }
}

internal sealed class ChatGptStreamReply(string requestMessageId)
{
    private const int MaxTextLength = 8 * 1024 * 1024;
    private const int MaxTurnNodes = 10000;
    private readonly HashSet<string> _turnNodes = new(StringComparer.Ordinal) { requestMessageId };
    private JsonObject? _message;
    private readonly StringBuilder _text = new();
    private int _channel;
    private int? _replyChannel;
    private string? _path;
    private string? _operation;
    private bool _retracted;

    public void Observe(JsonElement frame)
    {
        if (frame.ValueKind != JsonValueKind.Object)
            return;
        if (ChatGptJson.Get(frame, "c") is { ValueKind: JsonValueKind.Number } channel &&
            channel.TryGetInt32(out var number))
            _channel = number;
        var value = ChatGptJson.Get(frame, "v");
        var message = ChatGptJson.Get(value, "message");
        if (value.ValueKind == JsonValueKind.Undefined)
            message = ChatGptJson.Get(frame, "message");
        else
        {
            // Delta v1 reuses omitted envelope fields. A patch batch carries
            // its own paths, so it does not depend on the previous outer path.
            if (ChatGptJson.Get(frame, "p") is { ValueKind: JsonValueKind.String } path)
                _path = path.GetString();
            _operation = ChatGptJson.String(frame, "o") ?? _operation;
        }
        if (message.ValueKind == JsonValueKind.Object)
        {
            ObserveMessage(message);
            return;
        }
        if (_message is not null && _channel == _replyChannel &&
            value.ValueKind != JsonValueKind.Undefined)
            Apply(_path, _operation, value);
    }

    private bool BelongsToTurn(JsonElement message)
    {
        var metadata = ChatGptJson.Get(message, "metadata");
        var parent = ChatGptJson.String(metadata, "parent_id") ?? ChatGptJson.String(message, "parent_id");
        var streamingParent = ChatGptJson.String(metadata, "streaming_parent_id");
        var id = ChatGptJson.String(message, "id");
        return (parent is not null && parent != id && _turnNodes.Contains(parent)) ||
            (streamingParent is not null && streamingParent != id && _turnNodes.Contains(streamingParent));
    }

    private void ObserveMessage(JsonElement message)
    {
        var id = ChatGptJson.String(message, "id");
        var sameReply = _message is not null && id is not null &&
            id == (string?)_message["id"];
        // A new message on the same delta channel owns subsequent patches.
        // Keep the prior candidate for validation but stop applying its deltas.
        if (!sameReply && _channel == _replyChannel && id is not null)
            _replyChannel = null;
        var belongs = BelongsToTurn(message);
        if (id is not null && belongs && _turnNodes.Add(id) && _turnNodes.Count > MaxTurnNodes)
            throw new BrowserStreamProtocolException("ChatGPT stream exceeded the turn ancestry limit.");

        // A recap, system node or tool message can establish ancestry, but is
        // not a candidate for the visible text response.
        if (!ChatGptConversationState.IsVisibleTextAssistant(message))
        {
            if (sameReply)
            {
                _message = null;
                _replyChannel = null;
                _text.Clear();
                _retracted = true;
            }
            return;
        }
        if (!belongs)
        {
            if (sameReply)
                throw new BrowserStreamProtocolException("ChatGPT stream changed the final message ancestry.");
            return;
        }

        var parts = ChatGptJson.Get(ChatGptJson.Get(message, "content"), "parts");
        if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() != 1 ||
            parts[0].ValueKind != JsonValueKind.String)
            throw new BrowserStreamProtocolException("ChatGPT stream final message has an unsupported content structure.");
        if (_message is not null && !sameReply)
            throw new BrowserStreamProtocolException("ChatGPT stream contains multiple visible reply candidates.");
        _message = JsonSerializer.Deserialize<JsonObject>(message)!;
        // The builder owns the response text; the snapshot owns only its envelope.
        ((JsonArray)_message["content"]!["parts"]!)[0] = null;
        _replyChannel = _channel;
        _text.Clear();
        _retracted = false;
        if (!Append(parts[0]))
            throw new BrowserStreamProtocolException("ChatGPT stream final text exceeds its size limit.");
    }

    private static bool ConsumedMetadata(string name) => name is
        "parent_id" or "streaming_parent_id" or "gizmo_id" or "model_slug" or
        "resolved_model_slug" or "thinking_effort" or "reasoning_status" or
        "reasoning_start_time" or "reasoning_end_time" or "is_visually_hidden_from_conversation" or
        "content_references" or "attachments" or "tool_name" or "tool_invoked";

    private void Apply(string? path, string? operation, JsonElement value)
    {
        if (!TryApply(path, operation, value))
            throw new BrowserStreamProtocolException(
                $"ChatGPT stream contains an unsupported or invalid final-message delta: path={DiagnosticField(path)}, operation={DiagnosticField(operation)}, valueType={value.ValueKind}.");
    }

    private static string DiagnosticField(string? value) =>
        value is null ? "<missing>" : JsonSerializer.Serialize(value.Length > 256 ? value[..256] : value);

    private bool TryApply(string? path, string? operation, JsonElement value)
    {
        if (operation == "patch" && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var patch in value.EnumerateArray())
            {
                var target = ChatGptJson.Get(patch, "p");
                Apply(target.ValueKind == JsonValueKind.String ? target.GetString() : null,
                    ChatGptJson.String(patch, "o"), ChatGptJson.Get(patch, "v"));
            }
            return true;
        }
        if (path == "/message/content/parts/0")
        {
            if (operation is "add" or "replace") _text.Clear();
            else if (operation != "append") return false;
            return Append(value);
        }

        const string prefix = "/message/";
        if (path is null || !path.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var field = path[prefix.Length..];
        if (field == "metadata")
        {
            if (value.ValueKind != JsonValueKind.Object) return false;
            if (operation is "add" or "replace")
                _message!["metadata"] = new JsonObject();
            else if (operation != "append") return false;
            if (_message!["metadata"] is null) _message["metadata"] = new JsonObject();
            if (_message["metadata"] is not JsonObject metadata) return false;
            foreach (var property in value.EnumerateObject())
                if (ConsumedMetadata(property.Name))
                    metadata[property.Name] = JsonSerializer.Deserialize<JsonNode>(property.Value);
            return true;
        }
        if (field.StartsWith("metadata/", StringComparison.Ordinal))
        {
            var name = field["metadata/".Length..];
            // Ignore unrelated provider UI metadata, including nested DIL
            // deltas. Never silently discard mutations of consumed fields.
            if (!ConsumedMetadata(name.Split('/')[0])) return true;
            if (name.Contains('/') || value.ValueKind == JsonValueKind.Undefined) return false;
            if (_message!["metadata"] is null) _message["metadata"] = new JsonObject();
            if (_message["metadata"] is not JsonObject metadata) return false;
            if (operation is "add" or "replace")
                metadata[name] = JsonSerializer.Deserialize<JsonNode>(value);
            else if (operation == "append" && name is ("content_references" or "attachments") &&
                value.ValueKind == JsonValueKind.Array)
            {
                if (metadata[name] is null) metadata[name] = new JsonArray();
                if (metadata[name] is not JsonArray array) return false;
                foreach (var item in value.EnumerateArray())
                    array.Add(JsonSerializer.Deserialize<JsonNode>(item));
            }
            else return false;
            return true;
        }
        if (operation is not ("add" or "replace") || value.ValueKind == JsonValueKind.Undefined)
            return false;
        if (field is "status" or "end_turn" or "channel" or "recipient" or "weight" or
            "parent_id" or "author" or "attachments")
        {
            _message![field] = JsonSerializer.Deserialize<JsonNode>(value);
            return true;
        }
        return false;
    }

    private bool Append(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { } text || text.Length > MaxTextLength - _text.Length)
            return false;
        _text.Append(text);
        return true;
    }

    public JsonElement Complete(bool streamComplete, out string? recoveryReason)
    {
        recoveryReason = null;
        if (_message is null)
        {
            if (streamComplete && !_retracted)
                throw new BrowserStreamProtocolException("ChatGPT completed the stream without a visible reply belonging to the submitted turn.");
            recoveryReason = _retracted ? "final reply was retracted" : "stream ended without a final reply";
            return default;
        }
        ((JsonArray)_message["content"]!["parts"]!)[0] = _text.ToString();
        var message = JsonSerializer.SerializeToElement(_message);
        if (!BelongsToTurn(message))
            throw new BrowserStreamProtocolException("ChatGPT stream final message does not belong to the submitted turn.");
        recoveryReason = !ChatGptConversationState.IsVisibleTextAssistant(message) ? "final reply is not visible"
            : ChatGptJson.String(message, "status") != "finished_successfully" ? "final reply status is not finished_successfully"
            : !ChatGptJson.True(message, "end_turn") ? "final reply is missing end_turn=true"
            : ChatGptJson.MessageText(message) is null ? "final reply has no text"
            : null;
        return recoveryReason is null ? message : default;
    }
}

internal sealed record ChatGptConversationResult(
    string Text, string ParentMessageId, string? ProjectId, string? Model,
    IReadOnlyDictionary<string, string> Files, IReadOnlyList<string> SandboxPaths);

internal static class ChatGptConversationState
{
    internal static ChatGptConversationResult? Inspect(
        JsonElement conversation, string requestMessageId, ChatGptExecution execution,
        bool requireSuccessfulCompletion = false)
    {
        var mapping = ChatGptJson.Get(conversation, "mapping");
        var current = ChatGptJson.String(conversation, "current_node");
        var nodeId = current;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var messages = new List<JsonElement>();
        var foundRequest = false;
        for (var count = 0; count < 10000 && nodeId is not null && visited.Add(nodeId); count++)
        {
            if (mapping.ValueKind != JsonValueKind.Object ||
                !mapping.TryGetProperty(nodeId, out var node)) break;
            var message = ChatGptJson.Get(node, "message");
            if (message.ValueKind == JsonValueKind.Object)
            {
                if (ChatGptJson.String(ChatGptJson.Get(message, "author"), "role") == "user")
                {
                    if (ChatGptJson.String(message, "id") == requestMessageId)
                    {
                        foundRequest = true;
                        messages.Add(message);
                        break;
                    }
                    messages.Clear();
                }
                else
                {
                    messages.Add(message);
                }
            }
            nodeId = ChatGptJson.String(node, "parent");
        }

        if (!foundRequest)
            return null;
        var replies = messages.Take(messages.Count - 1).ToArray();
        var assistant = replies.FirstOrDefault(message => IsVisibleFinal(message) &&
            (!requireSuccessfulCompletion || ChatGptJson.String(message, "status") == "finished_successfully"));
        if (assistant.ValueKind != JsonValueKind.Object)
            return null;

        var resultExecution = new ChatGptExecution();
        foreach (var m in messages) resultExecution.ObserveMessage(m);

        var metadata = ChatGptJson.Get(assistant, "metadata");
        resultExecution.Model = ChatGptJson.String(metadata, "resolved_model_slug", "model_slug")
            ?? resultExecution.Model;
        resultExecution.ThinkingEffort = ChatGptJson.String(metadata, "thinking_effort")
            ?? resultExecution.ThinkingEffort;
        execution.MergeFinal(resultExecution);
        return CreateReply(assistant, replies, ChatGptJson.String(conversation, "gizmo_id"),
            execution,
            ChatGptJson.String(ChatGptJson.Get(messages[^1], "metadata"), "resolved_model_slug"));
    }

    internal static ChatGptConversationResult CreateReply(JsonElement assistant,
        IReadOnlyList<JsonElement> messages, string? projectId, ChatGptExecution execution,
        string? fallbackModel = null)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var message in messages)
            CollectFileRefs(message, files);
        var resolved = execution.Model ?? fallbackModel;
        var model = resolved is null ? null
            : ChatGptModelSelection.Id(resolved, execution.ThinkingEffort);
        var text = CitedText(assistant);
        return new(text, ChatGptJson.String(assistant, "id")!, projectId, model, files,
            ChatGptAccountFiles.FindSandboxPaths(text));
    }

    internal static bool IsVisibleTextAssistant(JsonElement message)
    {
        if (string.IsNullOrWhiteSpace(ChatGptJson.String(message, "id")) ||
            ChatGptJson.String(ChatGptJson.Get(message, "author"), "role") != "assistant")
            return false;
        var metadata = ChatGptJson.Get(message, "metadata");
        if (ChatGptJson.True(metadata, "is_visually_hidden_from_conversation") ||
            ChatGptJson.Number(message, "weight") == 0)
            return false;
        var channel = ChatGptJson.String(message, "channel");
        if (channel is not null && !channel.Equals("final", StringComparison.OrdinalIgnoreCase))
            return false;
        var recipient = ChatGptJson.String(message, "recipient");
        var type = ChatGptJson.String(ChatGptJson.Get(message, "content"), "content_type");
        return (recipient is null || recipient.Equals("all", StringComparison.OrdinalIgnoreCase)) &&
            type is null or "text" or "multimodal_text";
    }

    internal static bool IsVisibleFinal(JsonElement message) =>
        IsVisibleTextAssistant(message) && ChatGptJson.String(message, "status") != "in_progress" &&
        ChatGptJson.MessageText(message) is not null;

    private static string CitedText(JsonElement message)
    {
        var text = ChatGptJson.MessageText(message) ?? "";
        var refs = ChatGptJson.Get(ChatGptJson.Get(message, "metadata"), "content_references");
        if (refs.ValueKind == JsonValueKind.Array)
            foreach (var reference in refs.EnumerateArray())
            {
                var marker = ChatGptJson.String(reference, "matched_text");
                var alt = ChatGptJson.String(reference, "alt");
                if (marker is not null && marker.IndexOfAny(['\uE200','\uE201','\uE202','\uE203']) >= 0 &&
                    alt is not null)
                    text = text.Replace(marker, alt, StringComparison.Ordinal);
            }
        return Regex.Replace(Regex.Replace(text,
                "\uE200cite\uE202[^\uE201]*\uE201", "[citation unavailable]"),
            "\uE200memcite\uE201", "").Trim();
    }

    private static void CollectFileRefs(JsonElement value, Dictionary<string, string> refs)
    {
        var pointer = ChatGptJson.String(value, "asset_pointer");
        if (pointer is not null)
        {
            var match = Regex.Match(pointer, @"^(?:file-service|sediment)://(.+)$");
            if (match.Success) refs[match.Groups[1].Value] =
                ChatGptJson.String(value, "name") ?? "download";
        }
        var attachments = ChatGptJson.Get(value, "attachments");
        if (attachments.ValueKind == JsonValueKind.Array)
            foreach (var attachment in attachments.EnumerateArray())
                if (ChatGptJson.String(attachment, "id") is { } id)
                    refs[id] = ChatGptJson.String(attachment, "name") ?? "download";
        foreach (var child in ChatGptJson.Children(value))
            if (child.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                CollectFileRefs(child, refs);
    }
}
