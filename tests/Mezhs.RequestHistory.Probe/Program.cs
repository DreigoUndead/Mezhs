using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Mezhs;
using Mezhs.Api.Contracts;
using Mezhs.Browser;
using Mezhs.Configuration;
using Mezhs.Integrations;
using Mezhs.Integrations.Browser;
using Mezhs.Models;
using Mezhs.Services;
using Microsoft.Data.Sqlite;

var root = Directory.CreateTempSubdirectory("mezhs-request-history-test-");
try
{
    var providerBuilder = WebApplication.CreateSlimBuilder();
    providerBuilder.Logging.ClearProviders();
    await using var provider = providerBuilder.Build();
    provider.Urls.Add("http://127.0.0.1:0");
    provider.MapGet("/", () => Results.Text("<!doctype html><title>History probe</title>", "text/html"));
    provider.MapGet("/backend-api/models", () => Results.Json(new { ok = true }));
    provider.MapPost("/backend-api/f/conversation/prepare", () => Results.Json(new
    {
        conduit_token = (string?)null, reason = "prepare_not_ready"
    }));
    provider.MapGet("/redirect", () => Results.Redirect("/v1/models?secret=synthetic-query-secret"));
    provider.MapGet("/v1/models", () => Results.Text("synthetic-response-secret", "application/synthetic-media-secret"));
    provider.MapGet("/broken", async (HttpContext http) =>
    {
        http.Response.ContentLength = 100;
        await http.Response.WriteAsync("incomplete");
    });
    await provider.StartAsync();

    var repository = new DirectoryInfo(AppContext.BaseDirectory);
    while (!File.Exists(Path.Combine(repository.FullName, "Mezhs.sln")))
        repository = repository.Parent ?? throw new InvalidOperationException("Could not find the Mezhs repository.");
    var configPath = Path.Combine(root.FullName, "mezhs.yaml");
    var electronDirectory = Path.Combine(repository.FullName, "electron");
    await File.WriteAllTextAsync(configPath, $$"""
        storage:
          root: .
        transport:
          electronDirectory: '{{electronDirectory.Replace("'", "''")}}'
        connections:
          - id: probe
            integration: mock
        """);
    MezhsOptions.Initialize(new ConfigSource(configPath));
    var coreBuilder = WebApplication.CreateBuilder([]);
    coreBuilder.Logging.ClearProviders();
    coreBuilder.AddMezhsApi("http://127.0.0.1:0");
    await using var core = coreBuilder.Build();
    core.UseMezhsApi().MapMezhsApi();
    await core.StartAsync();

    var store = core.Services.GetRequiredService<ChatStore>();
    var host = new IntegrationHost(MezhsOptions.Transport.IdleMinutes, electronDirectory, store);
    var unverified = Path.Combine(AppContext.BaseDirectory, "Mezhs.Integrations.UnverifiedHistoryProbe.dll");
    File.Copy(Path.Combine(AppContext.BaseDirectory, "Mezhs.Integrations.Mock.dll"), unverified);
    try
    {
        try { _ = new IntegrationRegistry(MezhsOptions.Connections, host); throw new Exception("Unexpected unverified provider admission."); }
        catch (InvalidOperationException error) when (error.Message.Contains("not verified for request history")) { }
    }
    finally { File.Delete(unverified); }
    var chat = store.CreateChat(null);
    var message = new StoredMessage { MessageId = "msg_test", ChatId = chat.ChatId, ConnectionId = "probe",
        Role = "user", Content = "synthetic-prompt-secret", Status = MessageStatus.Completed };
    store.SaveMessageAndTouchChat(message, chat);
    using (var client = host.CreateProviderHttpClient("probe", new(provider.Urls.Single()), message.MessageId))
    {
        try { await client.GetAsync<object>("/redirect"); throw new Exception("Unexpected automatic redirect."); }
        catch (IntegrationHttpException error) when (error.StatusCode == HttpStatusCode.Redirect) { }
        await client.CallAsync(new HttpEndpoint<object, string>(HttpMethod.Get,
            "/v1/models?secret=synthetic-query-secret", HttpResultFormat.Text)
            { HistoryRoute = "/catalog/{model}" }, null);
        try
        {
            await client.CallAsync(new HttpEndpoint<object, object>(HttpMethod.Get, "/broken")
                { HistoryRoute = "/broken?secret=synthetic-label-secret" }, null);
            throw new Exception("Broken response unexpectedly completed.");
        }
        catch (HttpRequestException) { }
        catch (IOException) { }
    }

    using var api = new HttpClient { BaseAddress = new(core.Urls.Single()) };
    var route = $"/v1/integration-requests?chatId={chat.ChatId}";
    var first = await api.GetFromJsonAsync<IntegrationRequestPage>(route + "&limit=2");
    Require(first?.Requests.Count == 2 && first.NextBefore is not null, "History must return a bounded page.");
    Require(first!.Requests.All(row => row.MessageId == message.MessageId), "Turn rows must reuse the persisted message ID.");
    Require(first.Requests[0] is { Status: 200, Outcome: "body_failure", Route: "provider request" },
        "HTTP status must survive body failure and a label with a query must be discarded.");
    Require(first.Requests[1] is { Status: 200, Outcome: "completed", MediaType: "other", Route: "/catalog/{model}" },
        "Direct history must use the declared route template and discard an arbitrary response subtype.");
    var older = await api.GetFromJsonAsync<IntegrationRequestPage>(route + $"&before={first.NextBefore}");
    Require(older?.Requests is [{ Status: 302 }], "The explicit redirect must have its own row.");
    var persisted = await api.GetStringAsync(route);
    Require(!persisted.Contains("synthetic-", StringComparison.Ordinal), "Payload or query data escaped redaction.");

    // The first browser observation can arrive before a local attribution marker is resolved.
    const string epoch = "late-attribution";
    InvokeStore(store, "BeginRequestHistory", epoch, "probe", null);
    InvokeStore(store, "ObserveRequestHistory", epoch, "probe", new BrowserHttpObservation(1, "session", "request", 0,
        StartedAt: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Method: "POST", Route: "provider request", Category: "request"));
    store.DeleteChats([chat.ChatId]);
    InvokeStore(store, "ObserveRequestHistory", epoch, "probe", new BrowserHttpObservation(2, "session", "request", 0,
        MessageId: message.MessageId));
    InvokeStore(store, "ObserveRequestHistory", epoch, "probe", new BrowserHttpObservation(3, "session", "request", 0,
        Status: 200, Outcome: "completed"));
    InvokeStore(store, "EndRequestHistory", epoch, 3L);
    InvokeStore(store, "BeginRequestHistory", "empty-interruption", "probe", null);
    InvokeStore(store, "EndRequestHistory", "empty-interruption", null);
    InvokeStore(store, "BeginRequestHistory", "live-peer", "probe", null);
    InvokeStore(store, "BeginRequestHistory", "stale-owner", "probe", null);
    var pendingStart = Guid.NewGuid().ToString("N");
    var markerDirectory = Path.Combine(root.FullName, ".http-capture-start");
    File.WriteAllBytes(Path.Combine(markerDirectory, pendingStart + ".json"), JsonSerializer.SerializeToUtf8Bytes(new
    {
        epoch = pendingStart, connectionId = "probe", ownerPid = Environment.ProcessId, ownerStartedAt = 1,
        openedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
    }));
    using (var sqlite = new SqliteConnection($"Data Source={Path.Combine(root.FullName, "chats.sqlite")}"))
    {
        sqlite.Open();
        using var command = sqlite.CreateCommand();
        command.CommandText = "UPDATE IntegrationHttpCaptureEpochs SET OwnerStartedAt = 1 WHERE Id = 'stale-owner'";
        Require(command.ExecuteNonQuery() == 1, "Could not set the fixture's stale process identity.");
        command.CommandText = """
            ALTER TABLE IntegrationHttpRequests DROP COLUMN RequestSummary;
            ALTER TABLE IntegrationHttpRequests DROP COLUMN ResponseSummary;
            """;
        command.ExecuteNonQuery();
    }
    var reopenedStore = new ChatStore(MezhsOptions.Storage.Root);
    reopenedStore.Initialize();
    var after = await api.GetFromJsonAsync<IntegrationRequestPage>("/v1/integration-requests?connectionId=probe");
    Require(after?.Requests.Count == 0 && after.Gaps.Count == 3 && !File.Exists(Path.Combine(markerDirectory, pendingStart + ".json")),
        "A deleted request, empty interruption, stale owner, or crash before SQLite startup was not reconciled.");
    InvokeStore(store, "EndRequestHistory", "live-peer", 0L);
    Require(reopenedStore.GetIntegrationRequests(null, "probe", null, 50, false).Gaps.Count == 3,
        "A capture gap was not persisted or a live peer was incorrectly closed during store initialization.");

    var package = Path.Combine(electronDirectory, "node_modules", "electron");
    if (File.Exists(Path.Combine(package, "path.txt")))
    {
        var browserChat = store.CreateChat(null);
        var browserMessage = new StoredMessage { MessageId = "msg_browser", ChatId = browserChat.ChatId,
            ConnectionId = "probe", Role = "user", Content = "browser fixture", Status = MessageStatus.Completed };
        store.SaveMessageAndTouchChat(browserMessage, browserChat);
        var module = Path.Combine(root.FullName, "loopback-provider.cjs");
        var chatGptModule = Path.Combine(repository.FullName,
            "integrations", "Mezhs.Integrations.ChatGpt", "browser", "modules", "entry.js");
        await File.WriteAllTextAsync(module, $$"""
            const origin = {{System.Text.Json.JsonSerializer.Serialize(provider.Urls.Single())}};
            const { requestHistory } = require({{System.Text.Json.JsonSerializer.Serialize(chatGptModule)}});
            module.exports = { name: "Loopback", homeUrl: origin + "/", operations: {},
              requestHistory, http: {
              origin, pathPrefix: "/backend-api/",
              fetch: ({providerFetch, endpoint, options}) => providerFetch(origin + endpoint, options),
              nativeHooks: {
                async fixturePrepare({providerFetch, annotateResponse}) {
                  const response = await providerFetch(origin + "/backend-api/f/conversation/prepare", {
                    method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify({
                      conversation_id: "00000000-0000-0000-0000-000000000001",
                      parent_message_id: "00000000-0000-0000-0000-000000000002",
                      conversation_mode: { kind: "gizmo_interaction", gizmo_id: "g-p-00000000000000000000000000000003" },
                      model: "gpt-6-2-thinking", thinking_effort: "extended", client_prepare_dispatch: "debounced",
                      partial_query: { content: { content_type: "text", parts: ["synthetic-private-prepare-prompt"] } }
                    })
                  }, true);
                  const payload = await response.json();
                  if (payload.conduit_token === null) {
                    annotateResponse(response, "token_wrong_type", "field_null", "reason " + payload.reason);
                    throw new Error("Synthetic prepare failure.");
                  }
                  return {};
                }
              }
            } };
            """);
        await using (var browser = ((IBrowserIntegrationHost)host).CreateBrowserTransport("probe"))
        {
            await browser.InitializeAsync(new(Path.Combine(root.FullName, "browser-profile"), module));
            await using var context = browser.ForContext(browserChat.ChatId, false, browserMessage.MessageId);
            var result = await context.InvokeAsync<HttpTransportResponse>("typedHttp",
                new HttpTransportRequest("GET", "/backend-api/models", null, "application/json"));
            Require(result.StatusCode == 200, "Loopback typed browser operation failed.");
            try
            {
                await context.InvokeAsync<HttpTransportResponse>("typedHttp",
                    new HttpTransportRequest("POST", "/backend-api/f/conversation", "{}", "application/json",
                        NativeHook: "fixturePrepare"));
                throw new Exception("Failed fixture prepare unexpectedly submitted the conversation.");
            }
            catch (BrowserRequestNotSubmittedException) { }
        }
        var history = await api.GetFromJsonAsync<IntegrationRequestPage>($"/v1/integration-requests?chatId={browserChat.ChatId}");
        Require(history?.Requests is [
            { Method: "POST", Route: "/backend-api/f/conversation/prepare", Status: 200, Validation: "token_wrong_type",
                ResponseShape: "field_null", ResponseSummary: "reason prepare_not_ready", MessageId: "msg_browser" },
            { Method: "GET", Route: "/backend-api/models", Status: 200, Outcome: "completed", MessageId: "msg_browser" }
        ], "Observed Electron requests must retain status, turn, and validation, with no conversation POST.");
        var summary = history!.Requests[0].RequestSummary;
        Require(summary is not null && System.Text.RegularExpressions.Regex.IsMatch(summary,
            "^Mode gizmo_interaction / project [0-9a-f]{16} / conversation [0-9a-f]{16} / parent [0-9a-f]{16} / ") &&
            summary.Contains(" / model gpt-6-2-thinking / effort extended") &&
            summary.Contains(" / dispatch debounced") && summary.EndsWith(" / query text / query parts 1 / query text length 32"),
            "Prepare routing fields did not survive from Electron through SQLite into the API.");
        Require(!summary!.Contains("synthetic-private") && !summary.Contains("00000000-0000") &&
            !summary.Contains("g-p-00000000"), "Prepare summary retained a prompt or raw remote identifier.");
        Console.WriteLine("PASS: real Electron sidecar to Core history, including redacted prepare inputs and no conversation POST.");
    }
    else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
        throw new InvalidOperationException("Electron must be installed for the CI history probe.");

    // A competing Core host can hold SQLite's write lock. A request still completes
    // while the history writer waits and the observation is committed after release.
    using (var sqlite = new SqliteConnection($"Data Source={Path.Combine(root.FullName, "chats.sqlite")}"))
    {
        sqlite.Open();
        using var blockingWriter = sqlite.BeginTransaction();
        using var command = sqlite.CreateCommand();
        command.Transaction = blockingWriter;
        command.CommandText = "UPDATE IntegrationHttpCaptureEpochs SET CommittedAt = CommittedAt WHERE Id = 'live-peer'";
        Require(command.ExecuteNonQuery() == 1, "Could not take the fixture's SQLite write lock.");
        using var client = host.CreateProviderHttpClient("probe", new(provider.Urls.Single()), null);
        var result = await Task.Run(() => client.CallAsync(new HttpEndpoint<object, string>(HttpMethod.Get,
            "/v1/models", HttpResultFormat.Text), null)).WaitAsync(TimeSpan.FromSeconds(2));
        Require(result == "synthetic-response-secret", "A history write delayed the provider response.");
        Require(Directory.EnumerateFiles(markerDirectory, "*.json").Count() == 1,
            "The capture must retain a durable start even while SQLite is locked.");
        blockingWriter.Rollback();
    }
    var unlockedHistory = await api.GetFromJsonAsync<IntegrationRequestPage>("/v1/integration-requests?connectionId=probe");
    Require(unlockedHistory?.Requests.Any(row => row is { Route: "provider request", MessageId: null, Outcome: "completed" }) == true,
        "The history writer did not persist the unlabeled request with a generic route after releasing the write lock.");
    Require(!Directory.EnumerateFiles(markerDirectory, "*.json").Any(), "A committed capture left a transient start marker behind.");
    Console.WriteLine("PASS: Core request-history API, observed direct HTTP, pagination, late attribution, deletion, and capture gaps.");
}
finally
{
    SqliteConnection.ClearAllPools();
    root.Delete(recursive: true);
}

static void Require(bool pass, string message)
{
    if (!pass) throw new InvalidOperationException(message);
}

static void InvokeStore(ChatStore store, string method, params object?[] parameters) =>
    typeof(ChatStore).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(store, parameters);
