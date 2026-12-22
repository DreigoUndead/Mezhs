// V13 architecture sketch — uses BrowserIntegrationBase V4; synchronous, uncompiled.
// BrowserBase owns session creation/disposal, cookies, authentication-header refresh,
// login, browser visibility and error recovery. Only provider protocol is defined here.
// ApiIntegrationBase applies origin-scoped DefaultHeaders, then authentication
// RequestHeaders, then endpoint headers. The auth session lookup omits RequestHeaders.
// EndpointCollection.Get accepts an optional header dictionary, just like Post.
// Base creates the typed Turn for request.TurnId; the completed Respond event
// commits it with Conversation. ReadText, ReadJson and ReadEvents are shared readers.
// The browser-native request adapter from current source is not implemented here.
// Citation presentation belongs to the consumer of Turn.Message and Turn.Citations.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BaseModel = Mezhs.Integrations.Models.Model;
using Mezhs.Integrations.ChatGpt;
using Mezhs.Integrations.ChatGpt.Decoders;

namespace Mezhs.Integrations.ChatGpt.Models
{
    public sealed class Conversation : Mezhs.Integrations.Models.Conversation
    {
        [JsonIgnore] public string? InternalId
        {
            get => Data.GetValue<string>(nameof(InternalId));
            set => Data.SetValue(nameof(InternalId), value);
        }

        [JsonIgnore] public bool IsNew => InternalId is null;
        [JsonIgnore] public string? ParentId => IsNew ? "client-created-root" : ((Turn)LastTurn!).InternalId;
    }

    public sealed class File : Mezhs.Integrations.Models.File
    {
        [JsonIgnore] public string? InternalId
        {
            get => Data.GetValue<string>(nameof(InternalId));
            set => Data.SetValue(nameof(InternalId), value);
        }

        [JsonIgnore] public string UseCase => IsImage ? "multimodal" : "my_files";
    }

    public sealed record ToolCall(string Id, string Name, string Arguments);

    public sealed record Citation(
        [property: JsonPropertyName("matched_text")] string? MatchedText,
        [property: JsonPropertyName("alt")] string? Alt,
        [property: JsonPropertyName("ref_id")] string? RefId,
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("title")] string? Title);

    public sealed class Turn : Mezhs.Integrations.Models.Turn
    {
        [JsonIgnore] public string? InternalId
        {
            get => Data.GetValue<string>(nameof(InternalId));
            set => Data.SetValue(nameof(InternalId), value);
        }

        [JsonIgnore] public ToolCall[] ToolCalls
        {
            get => Data.GetValue<ToolCall[]>(nameof(ToolCalls)) ?? [];
            set => Data.SetValue(nameof(ToolCalls), value);
        }

        [JsonIgnore] public Citation[] Citations
        {
            get => Data.GetValue<Citation[]>(nameof(Citations)) ?? [];
            set => Data.SetValue(nameof(Citations), value);
        }
    }
}

namespace Mezhs.Integrations.ChatGpt
{
    [Integration("chatgpt-web-account")]
    public sealed class ChatGptAccountIntegration(IntegrationConnection connection)
        : BrowserIntegrationBase(connection, new Endpoints(connection))
    {
        private new Endpoints Endpoints => (Endpoints)base.Endpoints;
        private new Models.Conversation Conversation => (Models.Conversation)base.Conversation;
        private new Models.Turn Turn => (Models.Turn)base.Turn;

        protected override void InternalSend(IntegrationRequest request)
        {
            foreach (var file in request.Files.Cast<Models.File>())
                UploadFile(file);

            if (Conversation.IsNew && Endpoints.WorkspaceId is not null)
            {
                using var init = Call(Endpoints.Init.Complete(request));
            }

            using var prepared = Call(Endpoints.Prepare(Conversation).Complete(request));
            var conduit = ReadJson<JsonObject>(prepared).Text("conduit_token");

            using var send = Call(Endpoints.Send(Conversation, conduit).Complete(request));
            var decoder = new ConversationDecoder();
            foreach (var evt in ReadEvents(send))
            {
                if (!IsAlive) return;
                if (evt.Data == "[DONE]") continue;
                decoder.Feed(evt.Data);
                var message = decoder.Reply.Message;
                if (Turn.Message == message) continue;
                Turn.Message = message;
                OnRespond(Turn);
            }

            if (!IsAlive) return;
            var reply = decoder.Reply;
            var conversationId = decoder.ConversationId;
            if (!reply.IsComplete || reply.Id is null ||
                (Conversation.InternalId is null && conversationId is null))
                throw new InvalidDataException("ChatGPT did not return a completed reply.");
            if (Conversation.InternalId is not null && conversationId is not null &&
                Conversation.InternalId != conversationId)
                throw new InvalidDataException("ChatGPT returned a different conversation.");

            Turn.InternalId = reply.Id;
            Turn.Message = reply.Message;
            Turn.ToolCalls = decoder.ToolCalls;
            Turn.Citations = decoder.Citations;
            Turn.Files = DownloadFiles(decoder.Files, Conversation.InternalId ?? conversationId!);
            if (!IsAlive) return;

            Conversation.InternalId ??= conversationId;
            OnRespond(Turn, isComplete: true);
        }

        protected override IReadOnlyList<BaseModel> InternalGetModels()
        {
            using var response = Call(Endpoints.ModelCatalog);
            var decoder = new ModelDecoder();
            decoder.Feed(ReadText(response));
            return decoder.Models;
        }

        private void UploadFile(Models.File file)
        {
            using var created = Call(Endpoints.Files.Complete(file));
            var data = ReadJson<JsonObject>(created);
            file.InternalId = data["file_id"]!.GetValue<string>();

            var strategy = data.Get("direct_library_upload_strategy");
            if (strategy.Text("kind") == "direct_azure_multipart" && strategy.Get("part_count").Number() >= 2)
                throw new NotSupportedException("Multipart upload is not supported.");

            TransferUpload(data["upload_url"]!.GetValue<string>(), file.Path, file.Mime, data.Get("upload_headers"));

            using var processed = Call(Endpoints.ProcessFile.Complete(file));
            foreach (var evt in ReadEvents(processed))
            {
                var result = JsonNode.Parse(evt.Data);
                if (result.Text("file_id") != file.InternalId) continue;
                if ((result.Text("event") ?? evt.Event) is "file.processing.completed" or "file.processing.file_ready")
                    return;
            }
            throw new InvalidDataException("File processing did not complete.");
        }

        private IReadOnlyList<IntegrationOutputFile> DownloadFiles(IEnumerable<FileReference> references, string conversationId)
        {
            var files = new List<IntegrationOutputFile>();
            foreach (var file in references.DistinctBy(f => (f.IsSandbox, f.Value)))
            {
                using var response = Call(file.IsSandbox
                    ? Endpoints.SandboxDownload(conversationId, Turn.InternalId!, file.Value)
                    : Endpoints.FileDownload(file.Value));
                files.Add(TransferDownload(new Uri(Endpoints.Origin,
                    ReadJson<JsonObject>(response)["download_url"]!.GetValue<string>()).AbsoluteUri, file.Name));
            }
            return files;
        }
    }

    internal sealed class Endpoints(IntegrationConnection config)
        : BrowserEndpointCollection(config, "https://chatgpt.com/")
    {
        public override IReadOnlyDictionary<string, string> DefaultHeaders { get; } =
            new Dictionary<string, string> { ["Accept"] = "application/json" };

        public override string Login => Url("/login");

        public override Endpoint Session => Get("/api/auth/session",
            headers: new Dictionary<string, string> { ["Cache-Control"] = "no-cache, no-store" });

        public override bool IsAuthenticationCookie(string name) =>
            Regex.IsMatch(name, @"(?:^|[.-])session-token(?:\.\d+)?$", RegexOptions.IgnoreCase);

        public override IReadOnlyDictionary<string, string> AuthenticationHeaders(JsonObject session)
        {
            var headers = new Dictionary<string, string>();
            if (session.Text("accessToken") is not { Length: > 0 } token) return headers;
            headers["Authorization"] = "Bearer " + token;
            if (session.Get("account").Text("id") is { } accountId)
                headers["ChatGPT-Account-Id"] = accountId;
            return headers;
        }

        public bool Temporary =>
            bool.TryParse(Config.GetSetting("temporaryChat"), out var t) && t;

        // Stable resolved provider ID provided by connection configuration.
        public string? WorkspaceId => Temporary ? null : Config.GetSetting("workspaceId");

        public Endpoint ModelCatalog => Get("/backend-api/models?history_and_training_disabled=false");

        public Endpoint<IntegrationRequest> Init => Post<IntegrationRequest>(
            "/backend-api/conversation/init",
            body: _ => new JsonObject
            {
                ["gizmo_id"] = WorkspaceId,
                ["requested_default_model"] = null,
                ["conversation_id"] = null,
                ["timezone"] = Timezone(),
                ["timezone_offset_min"] = OffsetMinutes(),
                ["conversation_origin"] = null
            });

        public Endpoint<IntegrationRequest> Prepare(Models.Conversation conversation) => Post<IntegrationRequest>(
            "/backend-api/f/conversation/prepare",
            body: request =>
            {
                var body = CommonBody(request, conversation);
                body["conversation_mode"] = ConversationMode(conversation);
                body["client_prepare_state"] = "none";
                body["client_prepare_dispatch"] = "debounced";
                body["client_prepare_source"] = "composer_editor_state";
                body["partial_query"] = new JsonObject
                {
                    ["id"] = request.TurnId.ToString(),
                    ["author"] = new JsonObject { ["role"] = "user" },
                    ["content"] = new JsonObject
                    {
                        ["content_type"] = "text",
                        ["parts"] = new JsonArray(request.Message)
                    }
                };
                return body;
            },
            headers: _ => new Dictionary<string, string> { ["Accept"] = "*/*" });

        public Endpoint<IntegrationRequest> Send(Models.Conversation conversation, string? conduit) => Post<IntegrationRequest>(
            "/backend-api/f/conversation",
            body: request =>
            {
                var body = CommonBody(request, conversation);
                if (conversation.IsNew) body["conversation_mode"] = ConversationMode(conversation);

                body["client_prepare_state"] = conduit is null ? "sent" : "success";
                body["enable_message_followups"] = true;
                body["paragen_cot_summary_display_override"] = "allow";
                body["force_parallel_switch"] = "auto";

                var parts = new JsonArray();
                var attachments = new JsonArray();

                foreach (var file in request.Files.Cast<Models.File>())
                {
                    if (file.IsImage)
                        parts.Add(new JsonObject
                        {
                            ["content_type"] = "image_asset_pointer",
                            ["asset_pointer"] = "file-service://" + file.InternalId,
                            ["size_bytes"] = file.Size,
                            ["width"] = file.ImageWidth,
                            ["height"] = file.ImageHeight
                        });

                    var attachment = new JsonObject
                    {
                        ["id"] = file.InternalId,
                        ["name"] = file.Name,
                        ["mimeType"] = file.Mime,
                        ["size"] = file.Size
                    };
                    if (file.ImageWidth is not null)
                    {
                        attachment["width"] = file.ImageWidth;
                        attachment["height"] = file.ImageHeight;
                    }
                    attachments.Add(attachment);
                }

                parts.Add(request.Message);
                var metadata = new JsonObject
                {
                    ["selected_sources"] = new JsonArray(),
                    ["serialization_metadata"] = new JsonObject { ["custom_symbol_offsets"] = new JsonArray() },
                    ["submission_mode"] = "manual_send"
                };
                if (attachments.Count != 0) metadata["attachments"] = attachments;

                body["messages"] = new JsonArray(new JsonObject
                {
                    ["id"] = request.TurnId.ToString(),
                    ["author"] = new JsonObject { ["role"] = "user" },
                    ["create_time"] = request.CreatedAt.ToUnixTimeMilliseconds() / 1000d,
                    ["content"] = new JsonObject
                    {
                        ["content_type"] = request.Files.Cast<Models.File>().Any(f => f.IsImage)
                            ? "multimodal_text" : "text",
                        ["parts"] = parts
                    },
                    ["metadata"] = metadata
                });
                return body;
            },
            headers: _ =>
            {
                var headers = new Dictionary<string, string> { ["Accept"] = "text/event-stream" };
                if (conduit is not null) headers["x-conduit-token"] = conduit;
                return headers;
            });

        public Endpoint<Models.File> Files => Post<Models.File>(
            "/backend-api/files", body: d => new JsonObject
            {
                ["file_name"] = d.Name,
                ["file_size"] = d.Size,
                ["use_case"] = d.UseCase,
                ["mime_type"] = d.Mime,
                ["entry_surface"] = "chat_composer",
                ["timezone_offset_min"] = OffsetMinutes()
            });

        public Endpoint<Models.File> ProcessFile => Post<Models.File>(
            "/backend-api/files/process_upload_stream",
            body: d => new JsonObject
            {
                ["file_id"] = d.InternalId,
                ["use_case"] = d.UseCase,
                ["index_for_retrieval"] = !d.IsImage,
                ["file_name"] = d.Name,
                ["entry_surface"] = "chat_composer",
                ["mime_type"] = d.Mime
            },
            headers: d => new Dictionary<string, string> { ["Accept"] = "text/event-stream" });

        public Endpoint FileDownload(string id) =>
            Get("/backend-api/files/" + Escape(id) + "/download");

        public Endpoint SandboxDownload(string conversationId, string messageId, string path) =>
            Get("/backend-api/conversation/" + Escape(conversationId) +
                "/interpreter/download?message_id=" + Escape(messageId) +
                "&sandbox_path=" + Escape(path) + "&download_intent=true");

        // Shared by prepare and send, not a generic provider payload.
        private JsonObject CommonBody(IntegrationRequest request, Models.Conversation conversation)
        {
            var body = new JsonObject
            {
                ["action"] = "next",
                ["parent_message_id"] = conversation.ParentId,
                ["model"] = request.Model.Data.GetValue<string>("model_slug"),
                ["timezone_offset_min"] = OffsetMinutes(),
                ["timezone"] = Timezone(),
                ["system_hints"] = new JsonArray(),
                ["supports_buffering"] = true,
                ["supported_encodings"] = new JsonArray("v1"),
                ["client_contextual_info"] = new JsonObject
                {
                    ["app_name"] = "chatgpt.com",
                    ["has_web_push_capabilities"] = false,
                    ["web_push_notification_permission"] = "default"
                },
                ["local_function_names"] = new JsonArray("local.continue_in_work")
            };

            if (!conversation.IsNew) body["conversation_id"] = conversation.InternalId;
            if (request.Model.Data.GetValue<string>("thinking_effort") is { } effort) body["thinking_effort"] = effort;

            if (Temporary)
            {
                body["history_and_training_disabled"] = true;
                body["is_do_not_remember"] = false;
                if (conversation.IsNew) body["temporary_chat_requests_personalization"] = false;
            }
            return body;
        }

        private JsonObject ConversationMode(Models.Conversation conversation) =>
            !conversation.IsNew || WorkspaceId is null
                ? new JsonObject { ["kind"] = "primary_assistant" }
                : new JsonObject { ["kind"] = "gizmo_interaction", ["gizmo_id"] = WorkspaceId };

        private static int OffsetMinutes() =>
            -(int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;

        private static string Timezone()
        {
            var id = TimeZoneInfo.Local.Id;
            return TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) ? iana : id;
        }
    }

    // Generic JSON accessors; reuse existing shared helper if available.
    internal static class JsonRead
    {
        public static JsonNode? Get(this JsonNode? node, string key) => (node as JsonObject)?[key];
        public static string? Text(this JsonNode? node) =>
            node is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
        public static string? Text(this JsonNode? node, string key) => node.Get(key).Text();
        public static bool? Bool(this JsonNode? node) =>
            node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        public static double? Number(this JsonNode? node) =>
            node is JsonValue v && (v.TryGetValue<double>(out var n) ||
            double.TryParse(node.Text(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out n)) && double.IsFinite(n) ? n : null;
        public static IEnumerable<JsonNode?> Items(this JsonNode? node, string key) =>
            node.Get(key) is JsonArray array ? array : [];
    }
}

namespace Mezhs.Integrations
{
    public abstract class Decoder
    {
        protected List<JsonNode?> Data { get; } = [];

        public void Feed(string rawData) => Data.Add(JsonNode.Parse(rawData));
    }
}

namespace Mezhs.Integrations.ChatGpt.Decoders
{
    internal sealed record Reply(string? Id, string Message, bool IsComplete);
    internal sealed record FileReference(string Value, string Name, bool IsSandbox = false);

    internal sealed class ConversationDecoder : Decoder
    {
        public string? ConversationId => Data.Select(frame =>
            frame.Text("conversation_id") ?? frame.Get("v").Text("conversation_id") ??
            Snapshot(frame).Text("conversation_id")).LastOrDefault(id => id is not null);

        public Reply Reply
        {
            get
            {
                string? id = null, status = null;
                bool? end = null;
                var text = new StringBuilder();
                foreach (var c in Changes())
                {
                    var messageId = c.Message.Text("id");
                    if (c.Path is null && Visible(c.Message))
                    {
                        id = messageId;
                        status = c.Message.Text("status");
                        end = c.Message.Get("end_turn").Bool();
                        ReadText(text, c);
                    }
                    else if (id is not null && id == messageId)
                    {
                        if (c.Path is null || Hidden(c))
                        {
                            id = status = null;
                            end = null;
                            text.Clear();
                        }
                        else if (Visible(c.Message))
                        {
                            if (c.Path == "/message/status") status = c.Value.Text();
                            else if (c.Path == "/message/end_turn") end = c.Value.Bool();
                            else ReadText(text, c);
                        }
                    }
                }
                return new Reply(id, text.ToString(), status == "finished_successfully" && end != false);
            }
        }

        public Models.ToolCall[] ToolCalls => Changes()
            .Where(c => c.Message.Get("author").Text("role") == "assistant" &&
                        c.Message.Text("recipient") is not (null or "all") && c.Message.Text("id") is not null)
            .GroupBy(c => c.Message.Text("id")!)
            .Select(call =>
            {
                var arguments = new StringBuilder();
                foreach (var c in call) ReadText(arguments, c, tool: true);
                return new Models.ToolCall(call.Key, call.First().Message.Text("recipient")!, arguments.ToString());
            }).ToArray();

        public Models.Citation[] Citations => ReadArray(Reply.Id, "metadata", "content_references")
            .Select(r => new Models.Citation(r.Text("matched_text"), r.Text("alt"),
                r.Text("ref_id"), r.Text("url"), r.Text("title"))).ToArray();

        public IEnumerable<FileReference> Files
        {
            get
            {
                var reply = Reply;
                foreach (var a in ReadArray(reply.Id, "metadata", "attachments"))
                    if (a.Text("id") is { } id) yield return new FileReference(id, a.Text("name") ?? "download");
                foreach (var p in ReadArray(reply.Id, "content", "parts"))
                    if (p.Text("asset_pointer") is { } pointer && Regex.Match(pointer, @"^(?:file-service|sediment)://(.+)$") is { Success: true } asset)
                        yield return new FileReference(asset.Groups[1].Value, p.Text("name") ?? "download");
                foreach (Match match in Regex.Matches(reply.Message,
                    @"\]\(\s*(?:<sandbox:(?<path>/mnt/data/[^<>\r\n]+)>|sandbox:(?<path>/mnt/data/[^\s()<>]+))\s*\)",
                    RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))
                {
                    var path = Uri.UnescapeDataString(match.Groups["path"].Value);
                    if (!path.StartsWith("/mnt/data/", StringComparison.Ordinal) || path.Any(c => char.IsControl(c) || c is '\\' or ':' or '?' or '#' or '%') ||
                        path["/mnt/data/".Length..].Split('/').Any(p => p is "" or "." or "..")) continue;
                    yield return new FileReference(path, Path.GetFileName(path), IsSandbox: true);
                }
            }
        }

        // The three array fields we consume have the same replace/append semantics.
        private IEnumerable<JsonNode?> ReadArray(string? id, string section, string field)
        {
            var items = new List<JsonNode?>();
            var parent = "/message/" + section;
            var path = parent + "/" + field;
            foreach (var c in Changes().Where(c => id is not null && c.Message.Text("id") == id && Visible(c.Message)))
            {
                if (field == "parts" && c.Path == path + "/0" && c.Operation != "append")
                {
                    if (items.Count == 0) items.Add(c.Value); else items[0] = c.Value;
                    continue;
                }
                var value = c.Path is null ? c.Message.Get(section).Get(field) :
                    c.Path == parent ? c.Value.Get(field) : c.Path == path ? c.Value : null;
                if (value is null && c.Path is not null && c.Path != path) continue;
                if (c.Path != path || c.Operation != "append") items.Clear();
                if (value is JsonArray array) items.AddRange(array);
            }
            return items;
        }

        // Interpret the wire envelope only while reading. No reconstructed JSON tree.
        private sealed record Change(JsonNode Message, string? Path = null, string? Operation = null, JsonNode? Value = null);

        private IEnumerable<Change> Changes()
        {
            var channels = new Dictionary<int, JsonNode>();
            int channel = 0;
            string? path = null, op = null;
            foreach (var frame in Data)
            {
                if (frame.Get("c").Number() is { } c) channel = (int)c;
                path = frame.Text("p") ?? path;
                op = frame.Text("o") ?? op;
                if (Snapshot(frame) is { } message)
                {
                    channels[channel] = message;
                    yield return new Change(message);
                }
                else if (frame.Get("v") is { } value && channels.TryGetValue(channel, out var owner))
                {
                    if (op == "patch" && value is JsonArray batch)
                    {
                        foreach (var item in batch)
                            if (item.Text("p") is { } p) yield return new Change(owner, p, item.Text("o"), item.Get("v"));
                    }
                    else if (path is not null) yield return new Change(owner, path, op, value);
                }
            }
        }

        private static JsonNode? Snapshot(JsonNode? frame) => (frame.Get("v") ?? frame).Get("message");

        private static bool Visible(JsonNode message) =>
            message.Text("id") is not null && message.Get("author").Text("role") == "assistant" &&
            (message.Text("recipient") is null or "all") && (message.Text("channel") is null or "final") &&
            message.Get("metadata").Get("is_visually_hidden_from_conversation").Bool() != true &&
            message.Get("weight").Number() != 0 && (message.Get("content").Text("content_type") is null or "text" or "multimodal_text");

        private static bool Hidden(Change c) => c.Path switch
        {
            "/message/metadata" => c.Value.Get("is_visually_hidden_from_conversation").Bool() == true,
            "/message/metadata/is_visually_hidden_from_conversation" => c.Value.Bool() == true,
            "/message/weight" => c.Value.Number() == 0,
            _ => false
        };

        private static void ReadText(StringBuilder text, Change c, bool tool = false)
        {
            var content = c.Message.Get("content");
            var value = c.Path switch
            {
                null => tool ? content.Get("text") ?? content.Get("parts") : content.Get("parts"),
                "/message/content/parts" or "/message/content/parts/0" or "/message/content/text" => c.Value,
                _ => null
            };
            if (value is null && c.Path is not null) return;
            var rawToolText = c.Path is null && tool ? content.Get("text") : null;
            var part = rawToolText is not null ? rawToolText.Text() ?? rawToolText.ToJsonString() : value is JsonArray array
                ? string.Join("\n", array.Select(p => p.Text() ?? (tool ? p?.ToJsonString() : null)).OfType<string>())
                : value.Text() ?? (tool ? value?.ToJsonString() : null);
            if (part is null && c.Path is not null) return;
            if (c.Operation != "append") text.Clear();
            text.Append(part);
        }

    }

    internal sealed class ModelDecoder : Decoder
    {
        public IReadOnlyList<BaseModel> Models
        {
            get
            {
                var catalog = Data.LastOrDefault();
                var models = new List<BaseModel>();
                foreach (var version in catalog.Items("versions"))
                {
                    if (version.Get("enabled").Bool() == false) continue;
                    var name = version.Text("display_text_for_intelligence") ?? version.Text("display_text");
                    var presets = version.Items("intelligence_presets").ToArray();
                    if (presets.Length == 0)
                    {
                        if (version.Items("slugs").FirstOrDefault(n => n.Text() is not null).Text() is { } slug)
                            models.Add(Model(slug, name ?? slug));
                        continue;
                    }
                    foreach (var preset in presets)
                        if (preset.Text("preset_type") == "available" && preset.Get("enabled").Bool() != false &&
                            preset.Text("model_slug") is { } slug)
                            models.Add(Model(slug,
                                string.Join(" · ", new[] { name, preset.Text("selected_display_title") ?? preset.Text("title") }
                                    .Where(n => !string.IsNullOrWhiteSpace(n))), preset.Text("thinking_effort")));
                }
                if (models.Count == 0)
                    foreach (var model in catalog.Items("models"))
                        if ((model.Text("slug") ?? model.Text("id")) is { } slug)
                            models.Add(Model(slug, model.Text("title") ?? model.Text("display_name") ?? model.Text("name") ?? slug));
                return [Model("auto", "Default", id: "default"),
                    ..BaseModel.Normalize(models).Where(m => !string.Equals(m.Id, "default", StringComparison.OrdinalIgnoreCase))];
            }
        }

        private static BaseModel Model(string slug, string name, string? effort = null, string? id = null)
        {
            var model = new BaseModel
            {
                Id = id ?? (effort is null ? slug : slug + "::thinking-effort=" + effort),
                Name = name
            };
            model.Data.SetValue("model_slug", slug);
            if (effort is not null) model.Data.SetValue("thinking_effort", effort);
            return model;
        }
    }
}
