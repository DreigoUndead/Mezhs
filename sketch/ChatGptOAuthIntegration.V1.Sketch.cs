// V1 — documented Sign in with ChatGPT (plan usage), synchronous architecture sketch.
// https://developers.openai.com/siwc/token-sharing-open-source/sign-in
// https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference
// https://developers.openai.com/siwc/token-sharing-open-source/preview-limitations
// Not compiled or live-tested. Uses the proposed ApiIntegrationBase contract from BrowserBase V4.
// New request fields: History (previous completed base Turns, transient, not recursively saved),
// Instructions, Tools (name, description, JSON-schema parameters), ToolResults (call ID, output).
// Prior turns retain Request, ConnectionId, Message and durable file references. Switching
// connections replays neutral text/file history, not foreign provider-native call/reasoning items.
// ToolResults on a new request refer to pending calls made by this connection. The stored
// Request excludes its History projection and preserves input bytes via the existing file store.
// Shared JsonRead extensions (from the account sketch) and Decoder live in Mezhs.Integrations.
// Installation.HostId is a persisted per-installation urn:uuid:<random UUID>, not a connection ID.
// ConnectionCredentials.Lock serializes credential changes across instances/processes.
// Auth HTTP uses SendUnchecked, never provider bearer headers or automatic inference retries.
// NetworkDb MUST redact Authorization/Cookie headers everywhere and both auth request/response
// bodies. Sensitive auth endpoints below still log method, path, status and timing, not secrets.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Mezhs.Integrations.ChatGptOAuth.Models;
using Mezhs.Integrations.ChatGptOAuth.Decoders;
using BaseModel = Mezhs.Integrations.Models.Model;
using BaseTurn = Mezhs.Integrations.Models.Turn;
using IOFile = System.IO.File;

namespace Mezhs.Integrations.ChatGptOAuth.Models
{
    public sealed class Turn : BaseTurn
    {
        // The entire output array is the continuation state, not just displayed text.
        [JsonIgnore] public JsonArray OutputItems
        {
            get => Data.GetValue<JsonArray>(nameof(OutputItems)) ?? new JsonArray();
            set => Data.SetValue(nameof(OutputItems), value);
        }

        [JsonIgnore] public ToolCall[] ToolCalls => OutputItems
            .Where(item => item.Text("type") == "function_call")
            .Select(item => new ToolCall(item.Text("call_id")!, item.Text("name")!,
                item.Text("arguments")!, item.Text("namespace"))).ToArray();
    }

    public sealed record ToolCall(string Id, string Name, string Arguments, string? Namespace);
}

namespace Mezhs.Integrations.ChatGptOAuth
{
    [Integration("chatgpt-oauth")]
    public sealed class ChatGptOAuthIntegration(IntegrationConnection connection)
        : ApiIntegrationBase(connection, new Endpoints(connection))
    {
        private new Endpoints Endpoints => (Endpoints)base.Endpoints;
        private new Models.Turn Turn => (Models.Turn)base.Turn;
        private Authentication Auth => new(Connection.Id, Endpoints,
            endpoint => SendUnchecked(endpoint, Http), () => IsAlive);

        protected override IReadOnlyDictionary<string, string> RequestHeaders { get; set; } =
            new Dictionary<string, string>();

        public void Login() => SetToken(Auth.Login());

        protected override void OnError(Exception error)
        {
            if (error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
                SetToken(Auth.GetToken(RequestHeaders["Authorization"]["Bearer ".Length..]));
            else
                base.OnError(error);
        }

        private void SetToken(string token) => RequestHeaders = new Dictionary<string, string>
            { ["Authorization"] = "Bearer " + token };

        protected override void InternalSend(IntegrationRequest request)
        {
            SetToken(Auth.GetToken());
            using var response = Call(Endpoints.Send.Complete(request));
            var decoder = new ResponseDecoder();
            foreach (var evt in ReadEvents(response))
            {
                if (!IsAlive) return;
                if (evt.Data == "[DONE]") continue;
                decoder.Feed(evt.Data);
                decoder.ThrowIfFailed();
                var text = decoder.Message;
                if (text == Turn.Message) continue;
                Turn.Message = text;
                OnRespond(Turn);
            }

            if (!IsAlive) return;
            Turn.OutputItems = decoder.Output;
            Turn.Message = decoder.FinalMessage;
            OnRespond(Turn, isComplete: true);
        }

        protected override IReadOnlyList<BaseModel> InternalGetModels()
        {
            SetToken(Auth.GetToken());
            using var response = Call(Endpoints.ModelCatalog);
            var decoder = new ModelDecoder();
            decoder.Feed(ReadText(response));
            return decoder.Models;
        }
    }

    internal sealed class Endpoints(IntegrationConnection config)
        : EndpointCollection(config, "https://api.openai.com/")
    {
        public const string Resource = "https://api.openai.com/v1";
        public const string Issuer = "https://auth.openai.com";
        public const string PlanScope = "chatgpt.tokens.use.direct";
        private const string Scope = "openid profile email offline_access resource.invoke " + PlanScope;

        public override IReadOnlyDictionary<string, string> DefaultHeaders { get; } =
            new Dictionary<string, string> { ["Accept"] = "application/json" };

        public Endpoint ModelCatalog => Get("/v1/models");
        public Endpoint<IntegrationRequest> Send => Post<IntegrationRequest>("/v1/responses",
            body: request => new JsonObject
            {
                ["model"] = request.Model.Id,
                ["input"] = Input(request),
                ["instructions"] = request.Instructions,
                ["tools"] = Tools(request),
                ["store"] = false,
                ["stream"] = true
            }, headers: _ => new Dictionary<string, string> { ["Accept"] = "text/event-stream" });

        public string Login(OAuthAttempt attempt, string hostId, Credentials? saved)
        {
            var query = new Dictionary<string, string>
            {
                ["client_id"] = saved?.ClientId ?? "dynamic_agent_client",
                ["ext_agent_host_id"] = hostId,
                ["response_type"] = "code",
                ["redirect_uri"] = attempt.RedirectUri,
                ["scope"] = Scope,
                ["resource"] = Resource,
                ["state"] = attempt.State,
                ["nonce"] = attempt.Nonce,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = attempt.Challenge
            };
            if (saved is null) query["agent_name_hint"] = "MEŽS";
            if (saved?.IdToken is { } hint) query["id_token_hint"] = hint;
            return Issuer + "/api/accounts/authorize?" + string.Join("&", query.Select(p =>
                Escape(p.Key) + "=" + Escape(p.Value)));
        }

        // PostForm and sensitive are possible EndpointCollection additions, not new transports.
        private const string TokenUrl = Issuer + "/api/accounts/oauth/token";
        public Endpoint Token(OAuthAttempt attempt, string clientId, string code) =>
            PostForm(TokenUrl, new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["client_id"] = clientId,
                ["code"] = code, ["code_verifier"] = attempt.Verifier,
                ["redirect_uri"] = attempt.RedirectUri, ["resource"] = Resource
            }, sensitive: true);

        public Endpoint Refresh(Credentials saved) =>
            PostForm(TokenUrl, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = saved.ClientId,
                ["refresh_token"] = saved.RefreshToken!, ["resource"] = Resource
            }, sensitive: true);

        public Endpoint Discovery => Get(Issuer + "/.well-known/openid-configuration");

        private JsonArray Input(IntegrationRequest request)
        {
            var input = new JsonArray();
            foreach (var previous in request.History)
            {
                var native = previous is Models.Turn && previous.ConnectionId == Config.Id;
                AppendRequest(input, previous.Request, native);
                if (native)
                    foreach (var item in ((Models.Turn)previous).OutputItems)
                        input.Add(item?.DeepClone());
                else if (!string.IsNullOrEmpty(previous.Message))
                    input.Add(new JsonObject { ["role"] = "assistant", ["content"] = previous.Message });
            }
            AppendRequest(input, request, native: true);
            return input;
        }

        private static void AppendRequest(JsonArray input, IntegrationRequest request, bool native)
        {
            foreach (var result in request.ToolResults)
                input.Add(native
                    ? new JsonObject { ["type"] = "function_call_output", ["call_id"] = result.CallId, ["output"] = result.Output }
                    : new JsonObject { ["role"] = "user", ["content"] = "Tool result:\n" + result.Output });

            var content = new JsonArray();
            if (!string.IsNullOrEmpty(request.Message))
                content.Add(new JsonObject { ["type"] = "input_text", ["text"] = request.Message });
            foreach (var file in request.Files)
            {
                var bytes = Convert.ToBase64String(IOFile.ReadAllBytes(file.Path));
                content.Add(file.IsImage
                    ? new JsonObject { ["type"] = "input_image", ["image_url"] = $"data:{file.Mime};base64,{bytes}" }
                    : new JsonObject { ["type"] = "input_file", ["filename"] = file.Name, ["file_data"] = bytes });
            }
            if (content.Count != 0)
                input.Add(new JsonObject { ["role"] = "user", ["content"] = content });
        }

        private static JsonArray Tools(IntegrationRequest request) => request.Tools.Count == 0 ? new JsonArray() :
            new JsonArray(new JsonObject
            {
                ["type"] = "namespace", ["name"] = "mezhs", ["description"] = "MEŽS tools",
                ["tools"] = new JsonArray(request.Tools.Select(tool => (JsonNode)new JsonObject
                {
                    ["type"] = "function", ["name"] = tool.Name, ["description"] = tool.Description,
                    ["parameters"] = tool.Parameters.DeepClone(), ["strict"] = false
                }).ToArray())
            });
    }

    // Per-connection credential record. Persist separately from conversation/network data.
    internal sealed record Credentials(string ClientId, string? Subject = null, string? IdToken = null,
        string? AccessToken = null, string? RefreshToken = null, DateTimeOffset ExpiresAt = default,
        string[]? Scopes = null);

    internal sealed class Authentication(Guid connectionId, Endpoints endpoints,
        Func<Endpoint, HttpResponseMessage> send, Func<bool> isAlive)
    {
        public string GetToken(string? rejected = null)
        {
            using var lease = ConnectionCredentials.Lock(connectionId);
            var saved = ConnectionCredentials.Load<Credentials>(connectionId);
            if (saved?.AccessToken is { } token && token != rejected &&
                saved.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
                return token;

            if (saved?.RefreshToken is not null)
            {
                try { return SaveTokens(saved, Exchange(endpoints.Refresh(saved))); }
                catch (OAuthGrantException e) when (e.Code == "invalid_grant")
                {
                    // The renewable session has ended. Keep the registration, not its tokens.
                    saved = saved with { AccessToken = null, RefreshToken = null, ExpiresAt = default };
                    ConnectionCredentials.Save(connectionId, saved);
                }
            }
            return Login(saved);
        }

        public string Login()
        {
            using var lease = ConnectionCredentials.Lock(connectionId);
            return Login(ConnectionCredentials.Load<Credentials>(connectionId));
        }

        private string Login(Credentials? saved)
        {
            // OAuthAttempt is a proposed generic loopback/PKCE helper. Bind 127.0.0.1
            // to a free port, fixed /auth/callback path, generate state/nonce/verifier,
            // open system browser, validate callback state/errors and wait cancellably.
            // Never log the callback URL or the authorize URL containing the ID-token hint.
            using var attempt = OAuthAttempt.Start();
            var callback = attempt.Authorize(endpoints.Login(attempt, Installation.HostId, saved), isAlive);
            if (saved is not null && callback.ClientId is not null && callback.ClientId != saved.ClientId)
                throw new InvalidDataException("OAuth registration changed.");
            if (saved is null && (string.IsNullOrEmpty(callback.ClientId) || callback.ClientId == "dynamic_agent_client"))
                throw new InvalidDataException("OAuth did not return an issued client ID.");
            var registration = saved ?? new Credentials(callback.ClientId!);
            if (saved is null) ConnectionCredentials.Save(connectionId, registration);

            var data = Exchange(endpoints.Token(attempt, registration.ClientId, callback.Code));
            var idToken = data["id_token"]!.GetValue<string>();
            using var discovery = send(endpoints.Discovery);
            discovery.EnsureSuccessStatusCode();
            // Use an established OIDC validator: trusted discovery/JWKS over HTTPS, signature,
            // issuer, audience, expiry and nonce. Never trust a merely decoded JWT.
            // Its metadata/JWKS retrieval uses a secret-free transport, with no inference bearer.
            var identity = OidcIdentity.Validate(idToken, JsonNode.Parse(discovery.Content.ReadAsStream())!,
                Endpoints.Issuer, registration.ClientId, attempt.Nonce);
            if (registration.Subject is not null && registration.Subject != identity.Subject)
                throw new InvalidDataException("OAuth account changed.");
            return SaveTokens(registration with { Subject = identity.Subject, IdToken = idToken,
                RefreshToken = null, Scopes = null }, data);
        }

        private string SaveTokens(Credentials saved, JsonObject result)
        {
            var scopes = result.Text("scope")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? saved.Scopes ?? [];
            if (!scopes.Contains(Endpoints.PlanScope, StringComparer.Ordinal))
                throw new InvalidOperationException("ChatGPT plan usage was not authorized.");
            var token = result.Text("access_token");
            var seconds = result.Get("expires_in").Number();
            if (string.IsNullOrEmpty(token) || !string.Equals(result.Text("token_type"), "Bearer", StringComparison.OrdinalIgnoreCase)
                || seconds is null or <= 0)
                throw new InvalidDataException("Invalid OAuth token response.");
            // Retain the last validated ID-token hint rather than accepting an unvalidated
            // replacement from a refresh response. Rotate refresh/access/expiry atomically.
            var updated = saved with { AccessToken = token, RefreshToken = result.Text("refresh_token") ?? saved.RefreshToken,
                ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(seconds.Value), Scopes = scopes };
            ConnectionCredentials.Save(connectionId, updated);
            return token;
        }

        private JsonObject Exchange(Endpoint endpoint)
        {
            using var response = send(endpoint);
            var result = JsonNode.Parse(response.Content.ReadAsStream())!.AsObject();
            if (result.Text("error") is { } error) throw new OAuthGrantException(error);
            response.EnsureSuccessStatusCode();
            return result;
        }
    }

    internal sealed class OAuthGrantException(string code) : Exception("ChatGPT OAuth grant failed.")
    {
        public string Code { get; } = code;
    }
}

namespace Mezhs.Integrations.ChatGptOAuth.Decoders
{
    // Shared Decoder.Feed stores parsed raw events, as in the account integration.
    internal sealed class ResponseDecoder : Decoder
    {
        public string Message => string.Concat(Data.Where(e => e.Text("type") is
            "response.output_text.delta" or "response.refusal.delta").Select(e => e.Text("delta")));

        public JsonArray Output => Data.LastOrDefault(e => e.Text("type") == "response.completed")
            .Get("response").Get("output")?.DeepClone().AsArray()
            ?? throw new InvalidDataException("Responses stream ended without completion.");

        public string FinalMessage => string.Concat(Output.Where(item => item.Text("type") == "message")
            .SelectMany(item => item.Items("content"))
            .Select(part => part.Text("type") switch
            {
                "output_text" => part.Text("text"),
                "refusal" => part.Text("refusal"),
                _ => null
            }));

        public void ThrowIfFailed()
        {
            var evt = Data.LastOrDefault();
            if (evt.Text("type") is "response.failed" or "response.incomplete" or "error")
                throw new InvalidDataException(evt.Get("response").Get("error").Text("code")
                    ?? evt.Text("code") ?? evt.Text("type"));
        }
    }

    internal sealed class ModelDecoder : Decoder
    {
        public IReadOnlyList<BaseModel> Models => Data.LastOrDefault().Items("models")
            .Where(item => item.Text("visibility") == "list")
            .Select(item => new BaseModel { Id = item.Text("slug")!, Name = item.Text("display_name")! })
            .ToArray();
    }
}
