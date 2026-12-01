$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path ([IO.Path]::GetTempPath()) ('mezhs-chatgpt-typed-protocol-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir -Force | Out-Null
try {
  $integration = Join-Path $root 'integrations\Mezhs.Integrations.ChatGpt\Mezhs.Integrations.ChatGpt.csproj'
  @"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup><ProjectReference Include="$integration" /></ItemGroup>
</Project>
"@ | Set-Content (Join-Path $dir 'Protocol.csproj') -Encoding UTF8

@'
using System.Net.Http;
using System.Text.Json;
using Mezhs.Browser;
using Mezhs.Integrations;
using Mezhs.Integrations.ChatGpt;
using Mezhs.Integrations.Browser;

await TestNewChatMetadataAndCitations();
await TestVisibleFinalModelMetadataPrecedence();
await TestHiddenStreamMetadataExclusion(true, false);
await TestHiddenStreamMetadataExclusion(false, true);
await TestHiddenStreamMetadataExclusion(true, true);
await TestHiddenStreamMetadataExclusion(false, false);
await TestUserStreamMetadataExclusion();
await TestInaccessibleContinuationRestoration();
await TestLargeConversationPreflight();
await TestNativePreparationFailureIsNotSubmission();
await TestPostFailureNeverReplays();
await TestKnownConversationStreamInterruptionReconciles();
await TestAuthorizationFailureNeverReplays();
await TestMalformedEventIsNeverSilentlyReconciled();
// Minimal headers exercise each previously supported image layout.
await TestImageUploadAndDownload("png", [0,80,78,71,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,2,0,0,0,3]);
await TestImageUploadAndDownload("gif", [71,73,70,0,0,0,2,0,3,0]);
await TestImageUploadAndDownload("jpeg", [255,216,255,192,0,9,8,0,3,0,2,0]);
await TestImageUploadAndDownload("webp", WebpHeader("VP8X", [1,0,0,2,0,0], 24));
await TestImageUploadAndDownload("webp", WebpHeader("VP8 ", [2,0,3,0], 26));
await TestImageUploadAndDownload("webp", WebpHeader("VP8L", [47,1,128,0,0], 20));
await TestSandboxOutputDownload();
await TestSandboxOutputFailure();
await TestUploadRejectsStaleSseProcessingEvent();
Console.WriteLine("PASS: typed C# ChatGPT protocol - metadata, citations, restoration, no-replay, interruption, auth, files and SSE processing integrity");

static async Task TestNewChatMetadataAndCitations()
{
    var host = new FakeHost();
    await using var integration = NewIntegration(host);
    var activities = new List<IntegrationActivity>();
    var id = integration.CreateMessageId();
    var result = await integration.PromptAsync(Chat(activities.Add),
        new PromptRequest(id, "hello typed protocol",
            "requested-model::thinking-effort=extended", []));
    Verify(result.MessageId == "assistant-final", "wrong final assistant id");
    Verify(result.Text.Contains("[Example](https://example.org)"), "known citation not substituted");
    Verify(result.Text.Contains("[citation unavailable]"), "unknown citation was hidden");
    Verify(result.Model == "served-model::thinking-effort=high", "provider-confirmed served model/effort lost");
    Verify(host.Posts == 1 && host.SubmittedMessageId == id, "message id changed or prompt was replayed");
    var request = JsonDocument.Parse(host.SubmittedBody!);
    Verify(request.RootElement.GetProperty("messages")[0].GetProperty("content")
        .GetProperty("parts")[0].GetString() == "hello typed protocol", "prompt body changed");
    Verify(request.RootElement.GetProperty("model").GetString() == "requested-model", "requested model lost");
    Verify(request.RootElement.GetProperty("thinking_effort").GetString() == "extended", "requested effort lost");
    Verify(request.RootElement.GetProperty("parent_message_id").GetString() == "client-created-root",
        "new conversation ancestry changed");
    Verify(host.Calls.Any(c => c.Path.Contains("user_last_used_model_config") &&
        c.Path.Contains("thinking_effort=extended")), "model-preference PATCH was dropped");
    Verify(host.SubmittedNativeHook == "chatgptTurn" && host.SubmittedMessageId == id,
        "native per-turn security hook or scoped Stop identity missing");
    Verify(activities.Any(a => a.State == "thinking"), "stream reasoning progress missing");
    Verify(activities.Any(a => a.State == "responding"), "stream final-channel progress missing");
    Verify(activities.Any(a => a.State == "completed" && a.Analysis == "Analysis summary"),
        "final analysis propagation missing");
    Verify(activities.Any(a => a.Detail?.Contains("reasoning 3.5s") == true),
        "stream reasoning metadata not merged");
    Verify(activities.Any(a => a.Detail?.Contains("tools web.run") == true),
        "stream tool usage metadata not merged");
}

static async Task TestVisibleFinalModelMetadataPrecedence()
{
    var host = new FakeHost { ConflictingAssistantModels = true };
    await using var integration = NewIntegration(host);
    var result = await integration.PromptAsync(Chat(),
        new PromptRequest(integration.CreateMessageId(), "test model attribution",
            "requested-model::thinking-effort=extended", []));
    Verify(result.MessageId == "assistant-final", "visible final reply was not selected");
    Verify(result.Model == "served-model::thinking-effort=high",
        "hidden, zero-weight or analysis metadata displaced visible final model/effort");
    Verify(host.Posts == 1, "model attribution caused a duplicate submission");
}

static async Task TestHiddenStreamMetadataExclusion(bool hidden, bool zeroWeight)
{
    var host = new FakeHost { MissingFinalMetadata = true, HiddenStreamMetadata = true, HiddenStreamIsHidden = hidden, HiddenStreamIsZeroWeight = zeroWeight };
    await using var integration = NewIntegration(host);
    var result = await integration.PromptAsync(Chat(), new PromptRequest(integration.CreateMessageId(), "test hidden stream metadata", "requested-model", []));
    Verify(result.MessageId == "assistant-final", "incorrect visible final selection");
    var expected = hidden || zeroWeight ? "served-model::thinking-effort=high" : "early-stream-model::thinking-effort=minimal";
    Verify(result.Model == expected, "stream visibility metadata rule failed: " + result.Model);
    Verify(host.Posts == 1, "hidden stream attribution caused replay");
}
static async Task TestUserStreamMetadataExclusion()
{
    var host = new FakeHost { MissingFinalMetadata = true, UserStreamMetadata = true };
    await using var integration = NewIntegration(host);
    var result = await integration.PromptAsync(Chat(), new PromptRequest(integration.CreateMessageId(), "test user stream metadata", "requested-model", []));
    Verify(result.MessageId == "assistant-final", "user stream test selected wrong reply");
    Verify(result.Model == "served-model::thinking-effort=high", "user-authored stream metadata falsely attributed to served model: " + result.Model);
    Verify(host.Posts == 1, "user stream metadata caused replay");
}

static async Task TestInaccessibleContinuationRestoration()
{
    var host = new FakeHost { InaccessibleFirst = true };
    await using var integration = NewIntegration(host);
    var now = DateTimeOffset.UtcNow;
    var history = new ChatMessage[] {
        new("old-user", "account", "user", "older question", true, now.AddMinutes(-2)),
        new("old-answer", "account", "assistant", "older answer", true, now.AddMinutes(-1))
    };
    var chat = new ChatContext("chat", "account", "stale-conversation",
        (_, _, _, token) => Task.FromResult<IReadOnlyList<ChatMessage>>(history),
        remoteParentMessageId: "old-parent", restoreConversation: true);
    var result = await integration.PromptAsync(chat,
        new PromptRequest(integration.CreateMessageId(), "current question", null, []));
    Verify(result.Text.Contains("Example"), "restoration result missing");
    Verify(host.Posts == 1, "inaccessible conversation was submitted or replayed");
    Verify(host.Calls.Count(c => c.Path == "/backend-api/conversation/stale-conversation") == 1,
        "stale conversation was not checked exactly once before sending");
    Verify(host.SubmittedBody!.Contains("older question") && host.SubmittedBody.Contains("older answer")
        && host.SubmittedBody.Contains("current question"), "restoration omitted history");
}

static async Task TestLargeConversationPreflight()
{
    var host = new FakeHost { LargeContinuation = true };
    await using var integration = NewIntegration(host);
    var chat = new ChatContext("chat", "account", "existing",
        (_, _, _, _) => Task.FromResult<IReadOnlyList<ChatMessage>>([]),
        remoteParentMessageId: "previous-assistant");
    var result = await integration.PromptAsync(chat, new PromptRequest(
        integration.CreateMessageId(), "continue a large conversation", null, []));
    Verify(result.MessageId == "assistant-final" && host.Posts == 1,
        "Large accessible conversation was not continued exactly once.");
    Verify(host.Calls.Any(call => call.Path == "/backend-api/conversation/existing" &&
        call.HeadersOnly), "Continuation preflight must use a headers-only GET.");
}

static async Task TestNativePreparationFailureIsNotSubmission()
{
    var host = new FakeHost { NativePrepareFailure = true };
    await using var integration = NewIntegration(host);
    try {
        await integration.PromptAsync(Chat(), new PromptRequest(
            integration.CreateMessageId(), "native preparation failure", null, []));
        throw new Exception("Expected native preparation failure was not propagated.");
    } catch (BrowserRequestNotSubmittedException) { }
    Verify(host.Posts == 0, "pre-submission failure was counted as a conversation POST.");
    Verify(host.Calls.Count(c => c.Path == "/backend-api/f/conversation") == 1,
        "pre-submission failure re-dispatched the stream operation.");
}

static async Task TestPostFailureNeverReplays()
{
    var host = new FakeHost { FailPost = true };
    await using var integration = NewIntegration(host);
    try {
        await integration.PromptAsync(Chat(), new PromptRequest(
            integration.CreateMessageId(), "submit once", null, []));
        throw new Exception("ambiguous POST did not fail");
    } catch (InvalidOperationException e) when (e.Message.Contains("must not be resent")) { }
    Verify(host.Posts == 1, "ambiguous first POST was replayed");
}

static async Task TestKnownConversationStreamInterruptionReconciles()
{
    var host = new FakeHost { InterruptAfterId = true };
    await using var integration = NewIntegration(host);
    var result = await integration.PromptAsync(Chat(), new PromptRequest(
        integration.CreateMessageId(), "recover after id", null, []));
    Verify(host.Posts == 1, "stream interruption replayed the POST");
    Verify(result.MessageId == "assistant-final", "conversation was not reconciled");
}

static async Task TestAuthorizationFailureNeverReplays()
{
    var host = new FakeHost { AuthorizationPostFailure = true };
    await using var integration = NewIntegration(host);
    try {
        await integration.PromptAsync(Chat(), new PromptRequest(
            integration.CreateMessageId(), "blocked auth", null, []));
        throw new Exception("authorization failure did not propagate");
    } catch (BrowserAuthorizationRequiredException) { }
    Verify(host.Posts == 1, "authorization failure prompted a replay");
}

static async Task TestMalformedEventIsNeverSilentlyReconciled()
{
    var host = new FakeHost { MalformedEvent = true };
    await using var integration = NewIntegration(host);
    try
    {
        await integration.PromptAsync(Chat(), new PromptRequest(
            integration.CreateMessageId(), "malformed event", null, []));
        throw new Exception("Malformed stream JSON was incorrectly reconciled.");
    }
    catch (BrowserStreamProtocolException) { }
    Verify(host.Posts == 1, "Malformed stream caused a second POST.");
    Verify(!host.Calls.Any(c => c.Path == "/backend-api/conversation/conv-1"),
        "Malformed stream was incorrectly treated as a recoverable network interruption.");
}

static byte[] WebpHeader(string kind, byte[] dimensions, int offset)
{
    var bytes = new byte[30];
    System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
    System.Text.Encoding.ASCII.GetBytes("WEBP" + kind).CopyTo(bytes, 8);
    dimensions.CopyTo(bytes, offset);
    return bytes;
}

static async Task TestImageUploadAndDownload(string format, byte[] bytes)
{
    var host = new FakeHost { WithFiles = true };
    var image = Path.Combine(Path.GetTempPath(), "mezhs-test-" + Guid.NewGuid().ToString("N") + "." + format);
    var output = Path.Combine(Path.GetTempPath(), "mezhs-test-output-" + Guid.NewGuid().ToString("N"));
    var contentType = "image/" + format;
    await File.WriteAllBytesAsync(image, bytes);
    await File.WriteAllTextAsync(output, "sample artifact");
    host.DownloadPath = output;
    try {
        await using var integration = NewIntegration(host);
        var files = new[] { new IntegrationInputFile("local-test-file", image, "screenshot." + format, contentType, bytes.Length) };
        var result = await integration.PromptAsync(Chat(), new PromptRequest(
            integration.CreateMessageId(), "analyze screenshot", null, files));
        Verify(host.Transfers.Count == 2, "expected signed upload and output download");
        Verify(host.Transfers[0].Action == "upload" &&
            host.Transfers[0].ContentType == contentType, "wrong uploaded file");
        Verify(host.Transfers[1].Action == "download", "output was not fetched");
        Verify(host.SubmittedBody!.Contains("image_asset_pointer") &&
            host.SubmittedBody.Contains("file-service://file-1"), "multimodal pointer missing");
        using var submitted = JsonDocument.Parse(host.SubmittedBody!);
        var message = submitted.RootElement.GetProperty("messages")[0];
        var pointer = message.GetProperty("content").GetProperty("parts")[0];
        var attachment = message.GetProperty("metadata").GetProperty("attachments")[0];
        foreach (var item in new[] { pointer, attachment })
            Verify(item.GetProperty("width").GetInt32() == 2 &&
                item.GetProperty("height").GetInt32() == 3, format + " dimensions changed");
        Verify(result.Files is { Count: 1 } && result.Files[0].Path == output,
            "download artifact path was not propagated");
    }
    finally { File.Delete(image); File.Delete(output); }
}

static async Task TestSandboxOutputDownload()
{
    var host = new FakeHost { SandboxOutput = true };
    var output = Path.GetTempFileName();
    try
    {
        await File.WriteAllTextAsync(output, "sandbox artifact");
        host.DownloadPath = output;
        await using var integration = NewIntegration(host);
        var result = await integration.PromptAsync(Chat(), new PromptRequest(
            integration.CreateMessageId(), "generate file", null, []));
        var calls = host.Calls.Where(c => c.Path.Contains("/interpreter/download")).ToArray();
        Verify(calls.Length == 1, "sandbox links were duplicated or invalid paths accepted");
        Verify(calls[0].Method == "GET" &&
            calls[0].Path == "/backend-api/conversation/conv-1/interpreter/download" +
                "?message_id=assistant-final&sandbox_path=%2Fmnt%2Fdata%2Fhello%20world.txt&download_intent=true",
            "sandbox resolver did not bind the current conversation, assistant message and path");
        Verify(host.Transfers.Count == 1 && host.Transfers[0].Action == "download",
            "sandbox artifact did not use the shared signed transfer");
        Verify(result.Files is { Count: 1 } && result.Files[0].Path == output,
            "sandbox artifact was not returned");
        Verify(host.Posts == 1, "sandbox resolution replayed the submission");
    }
    finally { File.Delete(output); }
}

static async Task TestSandboxOutputFailure()
{
    var host = new FakeHost { SandboxOutput = true, SandboxFailure = true };
    await using var integration = NewIntegration(host);
    var activities = new List<IntegrationActivity>();
    var result = await integration.PromptAsync(Chat(activities.Add), new PromptRequest(
        integration.CreateMessageId(), "generate file", null, []));
    Verify(result.Text.Contains("hello%20world.txt") && (result.Files?.Count ?? 0) == 0,
        "best-effort failed sandbox lookup must preserve the text response");
    Verify(host.Posts == 1 && host.Transfers.Count == 0,
        "failed sandbox resolution triggered another submission or a transfer");
    Verify(activities.Any(a => a.Detail == "ChatGPT attachment resolution failed (HTTP 404)."),
        "sandbox resolution failure stage was not reported");
}

static async Task TestUploadRejectsStaleSseProcessingEvent()
{
    var host = new FakeHost { WithFiles = true, MisleadingProcessing = true };
    var file = Path.Combine(Path.GetTempPath(),
        "mezhs-stale-processing-" + Guid.NewGuid().ToString("N") + ".txt");
    await File.WriteAllTextAsync(file, "test document");
    try
    {
        await using var integration = NewIntegration(host);
        try
        {
            await integration.PromptAsync(Chat(), new PromptRequest(
                integration.CreateMessageId(), "read attached file", null,
                [new IntegrationInputFile("test-file", file, "document.txt",
                    "text/plain", new FileInfo(file).Length)]));
            throw new Exception("Stale SSE event falsely accepted bare NDJSON as upload success.");
        }
        catch (InvalidOperationException e) when (
            e.Message.Contains("file processing did not confirm success")) { }
        Verify(host.Posts == 0, "Upload processing did not stop before prompt submission.");
        Verify(host.Transfers.Count == 1, "Expected exactly one signed upload transfer.");
    }
    finally { File.Delete(file); }
}

static ChatGptAccountIntegration NewIntegration(FakeHost host) =>
    new(new IntegrationConnection("account", "Account", "chatgpt-web-account",
        new Dictionary<string,string?>()), host);

static ChatContext Chat(Action<IntegrationActivity>? report = null) =>
    new("chat", "account", null,
        (_, _, _, _) => Task.FromResult<IReadOnlyList<ChatMessage>>([]), reportActivity: report);

static void Verify(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class FakeHost : IBrowserIntegrationHost
{
    public int BrowserIdleMinutes => 0;
    public bool InaccessibleFirst, LargeContinuation, FailPost, InterruptAfterId,
        AuthorizationPostFailure, NativePrepareFailure, WithFiles, MalformedEvent, MisleadingProcessing,
        SandboxOutput, SandboxFailure, ConflictingAssistantModels, MissingFinalMetadata, HiddenStreamMetadata, HiddenStreamIsHidden, HiddenStreamIsZeroWeight, UserStreamMetadata;
    public string? DownloadPath, SubmittedBody, SubmittedMessageId, SubmittedNativeHook;
    public int Posts;
    public List<HttpTransportRequest> Calls { get; } = [];
    public List<Transfer> Transfers { get; } = [];
    public string GetConnectionRoot(string _) => Path.GetTempPath();
    public IChatBrowserTransport CreateBrowserTransport() => new FakeTransport(this);
}
record Transfer(string Action, string Url, string? ContentType);

sealed class FakeTransport(FakeHost host) : IChatBrowserTransport
{
    private static void Verify(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public string Name => "ProtocolFake";
    public Task InitializeAsync(BrowserTransportOptions _, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task ShowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public Task<TResult> InvokeAsync<TResult>(string operation,
        object? arguments = null, CancellationToken cancellationToken = default)
    {
        if (operation == "typedHttp")
        {
            var req = (HttpTransportRequest)arguments!;
            host.Calls.Add(req);
            return Result<TResult>(Http(req));
        }
        if (operation == "binaryTransfer")
        {
            var transfer = (Mezhs.Integrations.Browser.BrowserBinaryTransferRequest)arguments!;
            host.Transfers.Add(new Transfer(transfer.Action, transfer.Url, transfer.ContentType));
            var result = new Mezhs.Integrations.Browser.BrowserBinaryTransferResult(
                24, 200, transfer.Action == "download" ? host.DownloadPath : null, "text/plain");
            return Result<TResult>(result);
        }
        throw new Exception("Unexpected browser operation: " + operation);
    }

    public Task<TResult> InvokeWithEventsAsync<TResult>(string operation,
        object? arguments, Action<JsonElement> reportEvent,
        Action<BrowserOperationProgress>? reportProgress = null,
        CancellationToken cancellationToken = default)
    {
        var req = (HttpTransportRequest)arguments!;
        host.Calls.Add(req);
        if (host.NativePrepareFailure)
            throw new BrowserRequestNotSubmittedException("Browser HTTP request was not submitted; native preparation failed.");
        host.Posts++;
        host.SubmittedBody = req.Body;
        host.SubmittedMessageId = req.TurnMessageId;
        host.SubmittedNativeHook = req.NativeHook;
        if (host.AuthorizationPostFailure)
            throw new BrowserAuthorizationRequiredException("Authorization required.");
        if (host.FailPost)
            throw new InvalidOperationException("Connection interrupted.");
        using var parsed = JsonDocument.Parse(req.Body!);
        Verify(req.Stream && req.Path == "/backend-api/f/conversation" &&
            req.NativeHook == "chatgptTurn", "wrong stream transport mapping");
        Verify(req.TurnMessageId == parsed.RootElement.GetProperty("messages")[0]
            .GetProperty("id").GetString(), "stream Stop message id differs from payload id");
        if (host.WithFiles) {
            var prepare = JsonSerializer.Serialize(req.NativeArgs, Json);
            Verify(prepare.Contains("partial_query") && !prepare.Contains("image_asset_pointer"),
                "prepare payload must omit binary image pointers");
        }

        void Event(string text) => reportEvent(JsonSerializer.SerializeToElement(text));
        Event("""{"type":"message_marker","marker":"cot_token","conversation_id":"conv-1"}""");
        if (host.HiddenStreamMetadata) Event(JsonSerializer.Serialize(new { v = new { message = new { author = new { role = "assistant" }, weight = host.HiddenStreamIsZeroWeight ? 0 : 1, metadata = new { model_slug = "early-stream-model", thinking_effort = "minimal", is_visually_hidden_from_conversation = host.HiddenStreamIsHidden } } } }));
        if (host.UserStreamMetadata) Event(JsonSerializer.Serialize(new { v = new { message = new { author = new { role = "user" }, metadata = new { model_slug = "wrong-user-model", thinking_effort = "minimal" } } } }));
        if (host.MalformedEvent)
            Event("{malformed-json");
        Event("""{"type":"message_marker","marker":"final_channel_token"}""");
        Event("""{"v":{"message":{"author":{"role":"assistant"},"metadata":{"model_slug":"served-model","thinking_effort":"high","reasoning_start_time":100.25,"reasoning_end_time":103.75}}}}""");
        if (host.InterruptAfterId)
            throw new InvalidOperationException("Stream interrupted after conversation id.");
        return Result<TResult>(new HttpTransportResponse(200, "", "text/event-stream"));
    }

    private HttpTransportResponse Http(HttpTransportRequest req)
    {
        var path = req.Path;
        if (path.StartsWith("/backend-api/settings/user_last_used_model_config", StringComparison.Ordinal))
            return new(200, "", "application/json");
        if (path == "/backend-api/conversation/stale-conversation" && host.InaccessibleFirst)
            return new(404, "", ProviderCode: "conversation_inaccessible");
        if (path == "/backend-api/conversation/existing" && host.LargeContinuation)
            return new(200, req.HeadersOnly ? "" : new string('x', 16 * 1024 * 1024 + 1),
                "application/json");
        if (path == "/backend-api/files")
            return new(200, """{"file_id":"file-1","upload_url":"https://test.blob.core.windows.net/container/name","upload_headers":{"x-ms-meta-test":"ok"}}""");
        if (path == "/backend-api/files/process_upload_stream")
            return host.MisleadingProcessing
                ? new(200, "event: file.processing.completed\n" +
                    "data: {\"file_id\":\"someone-else\"}\n\n" +
                    "{\"file_id\":\"file-1\"}\n", "text/event-stream")
                : new(200, "{\"event\":\"file.processing.completed\",\"file_id\":\"file-1\"}\n",
                    "text/event-stream");
        if (path.StartsWith("/backend-api/conversation/conv-1/interpreter/download?", StringComparison.Ordinal))
            return host.SandboxFailure
                ? new(404, "", "application/json")
                : new(200, """{"download_url":"https://test.blob.core.windows.net/out/sandbox"}""");
        if (path == "/backend-api/files/file-output/download")
            return new(200, """{"download_url":"https://test.blob.core.windows.net/out/file"}""");
        if (path == "/backend-api/conversation/conv-1")
            return new(200, CompleteConversation(), "application/json");
        if (path.StartsWith("/backend-api/conversation/", StringComparison.Ordinal))
            return new(200, """{"conversation_id":"existing","mapping":{}}""");
        throw new Exception("Unexpected HTTP endpoint: " + path);
    }

    private string CompleteConversation()
    {
        var marker = "\uE200cite\uE202turn0search0\uE201";
        var missing = "\uE200cite\uE202turn0search4\uE201";
        object m1 = new {
            id = "assistant-final", author = new { role = "assistant" }, channel = "final",
            status = "finished_successfully",
            content = new { content_type = "text", parts = new [] { host.SandboxOutput
                ? "[file](sandbox:/mnt/data/hello%20world.txt) [duplicate](sandbox:/mnt/data/hello%20world.txt) " +
                  "[traversal](sandbox:/mnt/data/%2E%2E/secret.txt) [other](sandbox:/etc/passwd) " +
                  "[backslash](sandbox:/mnt/data/a%5Cb) [nested escape](sandbox:/mnt/data/%252E%252E/x) " +
                  "[remote](https://example.org/a.txt)"
                : "See " + marker + " and " + missing } },
            metadata = new { model_slug = host.MissingFinalMetadata ? null : "served-model", thinking_effort = host.MissingFinalMetadata ? null : "high",
                content_references = new [] { new { matched_text = marker,
                    alt = "[Example](https://example.org)" } },
                attachments = host.WithFiles ? new [] { new { id = "file-output", name = "answer.txt" } } : null }
        };
        object m2 = new {
            id = "analysis", author = new { role = "assistant" }, channel = "analysis",
            status = "finished_successfully",
            content = new { content_type = "text", parts = new [] { "Analysis summary" } },
            metadata = new { tool_name = "web.run", model_slug = host.ConflictingAssistantModels ? "wrong-analysis-model" : null, thinking_effort = host.ConflictingAssistantModels ? "minimal" : null }
        };
        object hidden = new {
            id = "assistant-hidden", author = new { role = "assistant" }, channel = "final",
            status = "finished_successfully",
            content = new { content_type = "text", parts = new [] { "Hidden response" } },
            metadata = new { model_slug = "wrong-hidden-model", thinking_effort = "low",
                is_visually_hidden_from_conversation = true }
        };
        object zeroWeight = new {
            id = "assistant-zero-weight", author = new { role = "assistant" }, channel = "final",
            status = "finished_successfully", weight = 0,
            content = new { content_type = "text", parts = new [] { "Suppressed response" } },
            metadata = new { model_slug = "wrong-zero-weight-model", thinking_effort = "minimal" }
        };
        object m3 = new {
            id = host.SubmittedMessageId, author = new { role = "user" },
            status = "finished_successfully",
            content = new { content_type = "text", parts = new [] { "hello" } },
            metadata = new { resolved_model_slug = "served-model" }
        };
        return JsonSerializer.Serialize(new {
            conversation_id = "conv-1", current_node = host.ConflictingAssistantModels ? "assistant-zero-weight" : "assistant-final",
            mapping = new Dictionary<string,object> {
                ["assistant-zero-weight"] = new { parent = "assistant-hidden", message = zeroWeight },
                ["assistant-hidden"] = new { parent = "assistant-final", message = hidden },
                ["assistant-final"] = new { parent = "analysis", message = m1 },
                ["analysis"] = new { parent = "user", message = m2 },
                ["user"] = new { parent = (string?)null, message = m3 }
            }
        }, Json);
    }

    private static Task<TResult> Result<TResult>(object value) =>
        Task.FromResult(JsonSerializer.Deserialize<TResult>(
            JsonSerializer.Serialize(value, Json), Json)!);
}
'@ | Set-Content (Join-Path $dir 'Program.cs') -Encoding UTF8

  dotnet run --project (Join-Path $dir 'Protocol.csproj') -c Release
  if ($LASTEXITCODE -ne 0) { throw "ChatGPT typed C# protocol probe failed: $LASTEXITCODE" }
}
finally { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }
