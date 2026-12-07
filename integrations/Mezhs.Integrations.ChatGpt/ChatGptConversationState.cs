using System.Net.Http;
using System.Text;
using System.Security.Cryptography;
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
    public string? ReasoningStatus { get; set; }
    public double? ReasoningStart { get; set; }
    public double? ReasoningEnd { get; set; }
    public bool ReasoningObserved { get; set; }
    public bool AnalysisObserved { get; set; }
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
        ReasoningStatus ??= ChatGptJson.String(metadata, "reasoning_status");
        var start = ChatGptJson.Number(metadata, "reasoning_start_time");
        var end = ChatGptJson.Number(metadata, "reasoning_end_time");
        if (ReasoningStatus is not null || start is not null || end is not null)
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
        if (role == "assistant" && ChatGptJson.String(message, "channel") == "analysis")
            AnalysisObserved = true;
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

    public void ObserveStream(JsonElement value)
    {
        var metadata = ChatGptJson.Get(value, "metadata");
        // Message metadata must pass through ObserveMessage so hidden/zero-weight
        // assistant nodes cannot contribute served-model or thinking-effort metadata.
        if (metadata.ValueKind == JsonValueKind.Object &&
            ChatGptJson.Get(value, "author").ValueKind != JsonValueKind.Object)
            ObserveMetadata(metadata);
        ObserveMessage(value);
        foreach (var child in ChatGptJson.Children(value))
            if (child.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                ObserveStream(child);
    }

    public void MergeFinal(ChatGptExecution other)
    {
        // Final conversation state is authoritative for the served model/effort.
        if (other.Model is not null) { Model = other.Model; ThinkingEffort = other.ThinkingEffort; }
        else ThinkingEffort ??= other.ThinkingEffort;
        ReasoningStatus ??= other.ReasoningStatus;
        ReasoningObserved |= other.ReasoningObserved;
        AnalysisObserved |= other.AnalysisObserved;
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
    public long ProgressVersion { get; private set; }
    private readonly Dictionary<int, string> _lastProgress = [];
    private int _progressChannel;
    private string? _progressOperation;
    private string? _progressPath;

    public void OnEvent(string data)
    {
        if (string.IsNullOrWhiteSpace(data) || data == "[DONE]") return;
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
        if (ConversationId is null && FindConversationId(value) is { } id)
        {
            ConversationId = id;
            ProgressVersion++;
        }
        ObserveProgress(value);
        _reply.Observe(value);
        execution.ObserveStream(value);
        if (ChatGptJson.String(value, "type") != "message_marker") return;
        switch (ChatGptJson.String(value, "marker"))
        {
            case "cot_token" when !_thinking:
                _thinking = true;
                ProgressVersion++;
                execution.ReasoningObserved = true;
                progress?.Invoke(new("thinking", "ChatGPT reported reasoning activity."));
                break;
            case "final_channel_token" when !_responding:
                _responding = true;
                ProgressVersion++;
                progress?.Invoke(new("responding", "ChatGPT is generating the visible response."));
                break;
        }
        }
    }

    private void ObserveProgress(JsonElement frame)
    {
        if (ChatGptJson.Get(frame, "c") is { ValueKind: JsonValueKind.Number } channel &&
            channel.TryGetInt32(out var number))
            _progressChannel = number;
        var value = ChatGptJson.Get(frame, "v");
        var message = ChatGptJson.Get(value, "message");
        if (value.ValueKind == JsonValueKind.Undefined)
            message = ChatGptJson.Get(frame, "message");
        else
        {
            if (ChatGptJson.Get(frame, "p") is { ValueKind: JsonValueKind.String } path)
                _progressPath = path.GetString();
            _progressOperation = ChatGptJson.String(frame, "o") ?? _progressOperation;
        }

        // Repeated heartbeat/active markers are not new progress. Count message
        // changes and provider append deltas, including repeated text tokens.
        JsonElement evidence;
        if (message.ValueKind == JsonValueKind.Object &&
            ChatGptJson.String(message, "id") is not null)
            evidence = message;
        else if (value.ValueKind != JsonValueKind.Undefined && _progressPath is not null &&
            (_progressPath.StartsWith("/message/", StringComparison.Ordinal) ||
                (_progressPath == "" && _progressOperation == "patch")))
        {
            if (_progressOperation == "append" && value.ValueKind == JsonValueKind.String &&
                value.GetString() is { Length: > 0 })
            {
                ProgressVersion++;
                return;
            }
            evidence = value;
        }
        else return;

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            _progressPath + "\\n" + _progressOperation + "\\n" + evidence.GetRawText())));
        if (_lastProgress.TryGetValue(_progressChannel, out var previous) && previous == key)
            return;
        // Bound observation state even if the provider emits arbitrary channel ids.
        if (_lastProgress.Count >= 128 && !_lastProgress.ContainsKey(_progressChannel))
            return;
        _lastProgress[_progressChannel] = key;
        ProgressVersion++;
    }

    public ChatGptConversationResult? TryGetReply()
    {
        if (ConversationId is null ||
            (expectedConversationId is not null && ConversationId != expectedConversationId) ||
            execution.Tools.Count > 0 || execution.AnalysisObserved)
            return null;
        var message = _reply.Complete();
        if (!ChatGptConversationState.IsVisibleFinal(message))
            return null;

        var final = new ChatGptExecution();
        final.ObserveMessage(message);
        if (final.Tools.Count > 0)
            return null;
        execution.MergeFinal(final);
        return ChatGptConversationState.CreateReply(message, [message], null, execution, null);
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
    private JsonObject? _message;
    private readonly StringBuilder _text = new();
    private int _channel;
    private int _replyChannel;
    private string? _path;
    private string? _operation;
    private bool _unsupported;

    public void Observe(JsonElement frame)
    {
        if (_unsupported || frame.ValueKind != JsonValueKind.Object)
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
            // Delta v1 omits fields that repeat from the previous delta.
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
            _unsupported = !Apply(_path, _operation, value);
    }

    private void ObserveMessage(JsonElement message)
    {
        var matchesTurn = ParentId(message) == requestMessageId &&
            ChatGptConversationState.IsVisibleAssistant(message);
        if (!matchesTurn)
        {
            _unsupported = _message is not null && _channel == _replyChannel;
            return;
        }

        var parts = ChatGptJson.Get(ChatGptJson.Get(message, "content"), "parts");
        if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() != 1 ||
            parts[0].ValueKind != JsonValueKind.String ||
            (_message is not null && (_replyChannel != _channel ||
                ChatGptJson.String(message, "id") != (string?)_message["id"])))
        {
            _unsupported = true;
            return;
        }
        _message = JsonSerializer.Deserialize<JsonObject>(message)!;
        _replyChannel = _channel;
        _text.Clear();
        _unsupported = !Append(parts[0]);
    }

    private bool Apply(string? path, string? operation, JsonElement value)
    {
        if (path == "" && operation == "patch" && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var patch in value.EnumerateArray())
                if (ChatGptJson.Get(patch, "p") is not { ValueKind: JsonValueKind.String } target ||
                    !Apply(target.GetString(), ChatGptJson.String(patch, "o"),
                        ChatGptJson.Get(patch, "v")))
                    return false;
            return true;
        }
        if (path == "/message/content/parts/0" && operation == "append")
            return Append(value);
        if (operation is not ("add" or "replace") || path is null ||
            value.ValueKind == JsonValueKind.Undefined)
            return false;
        if (path == "/message/content/parts/0")
        {
            _text.Clear();
            return Append(value);
        }

        const string prefix = "/message/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var field = path[prefix.Length..];
        if (field is "status" or "end_turn" or "channel" or "recipient" or "weight" or "metadata")
            _message![field] = JsonSerializer.Deserialize<JsonNode>(value);
        else if (field.StartsWith("metadata/", StringComparison.Ordinal) &&
            !field["metadata/".Length..].Contains('/') && _message!["metadata"] is JsonObject metadata)
            metadata[field["metadata/".Length..]] = JsonSerializer.Deserialize<JsonNode>(value);
        else
            return false;
        return true;
    }

    private bool Append(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { } text || text.Length > MaxTextLength - _text.Length)
            return false;
        _text.Append(text);
        return true;
    }

    public JsonElement Complete()
    {
        if (_unsupported || _message is null ||
            _message["content"] is not JsonObject content ||
            content["parts"] is not JsonArray { Count: 1 } parts)
            return default;

        parts[0] = _text.ToString();
        var message = JsonSerializer.SerializeToElement(_message);
        return ParentId(message) == requestMessageId &&
            ChatGptConversationState.IsVisibleFinal(message) &&
            ChatGptJson.String(message, "status") == "finished_successfully" &&
            ChatGptJson.True(message, "end_turn") ? message : default;
    }

    private static string? ParentId(JsonElement message) =>
        ChatGptJson.String(ChatGptJson.Get(message, "metadata"), "parent_id") ??
        ChatGptJson.String(message, "parent_id");
}

internal sealed record ChatGptConversationResult(
    string Text, string ParentMessageId, string? ProjectId, string? Model,
    IReadOnlyDictionary<string, string> Files, IReadOnlyList<string> SandboxPaths,
    string? Analysis);

internal static class ChatGptConversationState
{
    internal static (Func<ChatGptConversationResult>? Select, bool Active, string? ProgressKey) Inspect(
        JsonElement conversation, string requestMessageId, string? expectedConversationId,
        ChatGptExecution execution, bool openStream = false)
    {
        var conversationId = ChatGptJson.String(conversation, "conversation_id");
        var id = ChatGptJson.String(conversation, "id");
        if (expectedConversationId is null ||
            (conversationId is not null && conversationId != expectedConversationId) ||
            (id is not null && id != expectedConversationId) ||
            (openStream && conversationId is null && id is null))
            return (null, false, null);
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
                var role = ChatGptJson.String(ChatGptJson.Get(message, "author"), "role");
                if (ChatGptJson.String(message, "id") == requestMessageId)
                {
                    foundRequest = role == "user";
                    messages.Add(message);
                    break;
                }
                // Never cross a later user turn to reach the submitted request.
                if (role == "user") break;
                messages.Add(message);
            }
            nodeId = ChatGptJson.String(node, "parent");
        }

        if (!foundRequest)
            return (null, false, null);
        var replies = messages.Take(messages.Count - 1).ToArray();
        var active = replies.Any(m => ChatGptJson.String(m, "status") == "in_progress");
        var key = openStream ? ConversationProgressKey(messages) : null;
        var assistant = openStream
            ? replies.FirstOrDefault(IsVisibleAssistant)
            : replies.FirstOrDefault(IsVisibleFinal);
        if (assistant.ValueKind != JsonValueKind.Object || !IsVisibleFinal(assistant) ||
            (openStream && (active ||
                ChatGptJson.String(assistant, "status") != "finished_successfully" ||
                !ChatGptJson.True(assistant, "end_turn"))))
            return (null, active, key);

        // A recovery observation must not mutate stream execution state. Only
        // the selected result merges metadata and maps the final reply.
        return (() => SelectReply(conversation, messages, replies, assistant, execution), active, key);
    }

    private static string ConversationProgressKey(IReadOnlyList<JsonElement> messages)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var message in messages)
        {
            foreach (var field in new[] { "id", "status", "channel", "recipient", "end_turn", "content" })
            {
                var value = ChatGptJson.Get(message, field);
                if (value.ValueKind != JsonValueKind.Undefined)
                    hash.AppendData(Encoding.UTF8.GetBytes(value.GetRawText() + "\\n"));
            }
            var metadata = ChatGptJson.Get(message, "metadata");
            foreach (var field in new[] { "reasoning_status", "reasoning_start_time", "reasoning_end_time",
                "tool_name", "tool_invoked" })
            {
                var value = ChatGptJson.Get(metadata, field);
                if (value.ValueKind != JsonValueKind.Undefined)
                    hash.AppendData(Encoding.UTF8.GetBytes(value.GetRawText() + "\\n"));
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static ChatGptConversationResult SelectReply(JsonElement conversation,
        IReadOnlyList<JsonElement> messages, IReadOnlyList<JsonElement> replies,
        JsonElement assistant, ChatGptExecution execution)
    {
        var analysis = string.Join("\n\n", replies.Where(m =>
            ChatGptJson.String(ChatGptJson.Get(m, "author"), "role") == "assistant" &&
            ChatGptJson.String(m, "channel") == "analysis")
            .Select(ChatGptJson.MessageText).Where(x => x is not null).Reverse()).Trim();
        var analysisText = analysis.Length == 0 ? null : analysis;
        var resultExecution = new ChatGptExecution();
        foreach (var m in messages) resultExecution.ObserveMessage(m);

        var metadata = ChatGptJson.Get(assistant, "metadata");
        resultExecution.Model = ChatGptJson.String(metadata, "resolved_model_slug", "model_slug")
            ?? resultExecution.Model;
        resultExecution.ThinkingEffort = ChatGptJson.String(metadata, "thinking_effort")
            ?? resultExecution.ThinkingEffort;
        execution.MergeFinal(resultExecution);
        return CreateReply(assistant, replies, ChatGptJson.String(conversation, "gizmo_id"),
            execution, analysisText,
            ChatGptJson.String(ChatGptJson.Get(messages[^1], "metadata"), "resolved_model_slug"));
    }

    internal static ChatGptConversationResult CreateReply(JsonElement assistant,
        IReadOnlyList<JsonElement> messages, string? projectId, ChatGptExecution execution,
        string? analysis, string? fallbackModel = null)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var message in messages)
            CollectFileRefs(message, files);
        var resolved = execution.Model ?? fallbackModel;
        var model = resolved is null ? null
            : ChatGptModelSelection.Id(resolved, execution.ThinkingEffort);
        var text = CitedText(assistant);
        return new(text, ChatGptJson.String(assistant, "id")!, projectId, model, files,
            ChatGptAccountFiles.FindSandboxPaths(text), analysis);
    }

    internal static bool IsVisibleAssistant(JsonElement message)
    {
        if (ChatGptJson.String(message, "id") is null ||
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
        return recipient is null || recipient.Equals("all", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsVisibleFinal(JsonElement message)
    {
        if (!IsVisibleAssistant(message) || ChatGptJson.String(message, "status") == "in_progress")
            return false;
        var type = ChatGptJson.String(ChatGptJson.Get(message, "content"), "content_type");
        return (type is null or "text" or "multimodal_text") &&
            ChatGptJson.MessageText(message) is not null;
    }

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
