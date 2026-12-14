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
using System.Net;
using System.Text.Json;
using Mezhs.Browser;
using Mezhs.Integrations;
using Mezhs.Integrations.ChatGpt;
using Mezhs.Integrations.Browser;

await TestNewChatMetadataAndCitations();
await TestTemporaryInitialMapping();
await TestTemporaryContinuationPrepare();
await TestTemporaryProjectRejection();
await TestInaccessibleContinuationRestoration(true);
await TestPerTurnModelSelection();
await TestOverlappingModelSelections();
await TestStreamReply(false);
await TestStreamReply(true);
await TestContinuationIdentityOnMismatchedStream();
await TestProjectStream("g-p-test", false);
await TestProjectStream("g-p-wrong", true);
await TestUnsupportedContentDelta(false);
await TestUnsupportedContentDelta(true);
await TestRecoveryReason(true);
await TestRecoveryReason(false);
await TestUnrelatedMetadataIgnored();
await TestReusedDeltaChannel();
await TestUnrelatedCompletedReply();
await TestStreamWithAnalysisCompletesWithoutRead(false);
await TestStreamWithAnalysisCompletesWithoutRead(true);
await TestPatchedStreamVisibilityRevalidated();
await TestSingleRecoveryRead(false);
await TestSingleRecoveryRead(true);
await TestVisibleFinalModelMetadataPrecedence();
await TestHiddenStreamMetadataExclusion(true, false);
await TestHiddenStreamMetadataExclusion(false, true);
await TestHiddenStreamMetadataExclusion(true, true);
await TestHiddenStreamMetadataExclusion(false, false);
await TestUserStreamMetadataExclusion();
await TestInaccessibleContinuationRestoration();
await TestGenericSend404DoesNotRestore();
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
    var host = new FakeHost { StreamAnalysis = true };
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
    Verify(!host.Calls.Any(c => c.Method == "PATCH"), "turn mutated account settings");
    Verify(host.SubmittedNativeHook == "chatgptTurn" && host.SubmittedMessageId == id,
        "native per-turn security hook or scoped Stop identity missing");
    Verify(activities.Any(a => a.State == "thinking"), "stream reasoning progress missing");
    Verify(activities.Any(a => a.State == "responding"), "stream final-channel progress missing");
    Verify(activities.Any(a => a.Detail?.Contains("reasoning 3.5s") == true),
        "stream reasoning metadata not merged");
    Verify(activities.Any(a => a.Detail?.Contains("tools web.run") == true),
        "stream tool usage metadata not merged");
}

static async Task TestTemporaryInitialMapping()
{
    var host = new FakeHost { TemporaryChat = true };
    await using var integration = NewIntegration(host);
    await integration.PromptAsync(Chat(), new PromptRequest(integration.CreateMessageId(), "temporary test", null, []));
    var request = host.Calls.Single(c => c.NativeHook == "chatgptTurn");
    using var body = JsonDocument.Parse(request.Body!);
    using var native = JsonDocument.Parse(JsonSerializer.Serialize(request.NativeArgs, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    Verify(native.RootElement.GetProperty("temporaryChat").GetBoolean(), "Temporary URL hook missing");
    foreach (var payload in new[] { body.RootElement, native.RootElement.GetProperty("prepare") })
    {
        Verify(payload.GetProperty("history_and_training_disabled").GetBoolean() && !payload.GetProperty("is_do_not_remember").GetBoolean() && !payload.GetProperty("temporary_chat_requests_personalization").GetBoolean(), "Initial native temporary flags changed");
        Verify(!payload.TryGetProperty("conversation_mode", out _) && !payload.TryGetProperty("conversation_id", out _), "Initial temporary payload synthesized a regular mode or conversation ID");
    }
}

static async Task TestTemporaryContinuationPrepare()
{
    var host = new FakeHost { TemporaryChat = true };
    await using var integration = NewIntegration(host);
    await integration.PromptAsync(Chat(continuation: true), new PromptRequest(integration.CreateMessageId(), "continuation test", null, []));
    var request = host.Calls.Single(c => c.NativeHook == "chatgptTurn");
    using var body = JsonDocument.Parse(request.Body!);
    using var native = JsonDocument.Parse(JsonSerializer.Serialize(request.NativeArgs, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    var prepare = native.RootElement.GetProperty("prepare");
    Verify(prepare.GetProperty("history_and_training_disabled").GetBoolean() && !prepare.GetProperty("is_do_not_remember").GetBoolean() && !prepare.TryGetProperty("temporary_chat_requests_personalization", out _), "Verified native continuation prepare flags changed");
    foreach (var payload in new[] { body.RootElement, prepare })
        Verify(payload.GetProperty("conversation_id").GetString() == "conv-1" && payload.GetProperty("parent_message_id").GetString() == "previous", "Continuation lost provider identity or parent");
}

static async Task TestTemporaryProjectRejection()
{
    var host = new FakeHost { TemporaryChat = true, Workspace = true };
    await using var integration = NewIntegration(host);
    try
    {
        await integration.PromptAsync(Chat(), new PromptRequest(integration.CreateMessageId(), "project test", null, []));
        throw new Exception("Unverified temporary project combination was accepted");
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("temporary chat with a project")) { }
    Verify(host.Posts == 0, "Temporary project rejection submitted a prompt");
}

static async Task TestStreamReply(bool followUp)
{
    var host = new FakeHost { StreamReply = true };
    await using var integration = NewIntegration(host);
    var chat = Chat(continuation: followUp);
    var messageId = integration.CreateMessageId();
    var result = await integration.PromptAsync(chat,
        new PromptRequest(messageId, "hello typed protocol", "auto", []));
    Verify(result.Text == "Hello world! [Example](https://example.org)",
        "stream deltas or citations were lost");
    Verify(result.MessageId == "assistant-final", "stream reply did not preserve the parent for the next turn");
    Verify(result.Model == "served-model::thinking-effort=high", "stream reply lost the served model");
    var reads = host.Calls.Where(c => c.Method == "GET" && c.Path == "/backend-api/conversation/conv-1").ToArray();
    Verify(reads.Length == 0, "complete stream triggered a conversation read");
    Verify(host.Posts == 1, "complete stream replayed the prompt");
    Verify(host.HistoryMessageId == messageId, "account transport did not receive the history message id");
}

static async Task TestContinuationIdentityOnMismatchedStream()
{
    var host = new FakeHost { StreamReply = true, StreamConversationId = "unexpected-conversation" };
    await using var integration = NewIntegration(host);
    try
    {
        await integration.PromptAsync(Chat(continuation: true),
            new PromptRequest(integration.CreateMessageId(), "continue existing conversation", "auto", []));
        throw new Exception("mismatched conversation unexpectedly completed");
    }
    catch (BrowserStreamProtocolException error) when (error.Message.Contains("unexpected conversation ID")) { }
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/")),
        "conversation identity mismatch triggered a conversation read");
    Verify(host.Posts == 1, "conversation identity mismatch replayed the prompt");
}

static async Task TestProjectStream(string projectId, bool mismatch)
{
    var host = new FakeHost { StreamReply = true, Workspace = true, StreamProjectId = projectId };
    await using var integration = NewIntegration(host);
    try
    {
        var result = await integration.PromptAsync(Chat(),
            new PromptRequest(integration.CreateMessageId(), "project turn", "auto", []));
        Verify(!mismatch && result.MessageId == "assistant-final", "wrong project stream was accepted");
    }
    catch (BrowserStreamProtocolException error) when (mismatch && error.Message.Contains("unexpected project ID")) { }
    Verify(host.Calls.Any(c => c.Method == "POST" && c.Path == "/backend-api/conversation/init"),
        "project creation was not exercised");
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/")),
        "project identity present in stream still triggered a conversation read");
    Verify(host.Posts == 1, "project stream replayed the prompt");
}

static async Task TestUnsupportedContentDelta(bool nested)
{
    var host = new FakeHost { StreamReply = true, UnsupportedContentDelta = true, NestedUnsupportedDelta = nested };
    await using var integration = NewIntegration(host);
    try
    {
        await integration.PromptAsync(Chat(),
            new PromptRequest(integration.CreateMessageId(), "unsupported delta", "auto", []));
        throw new Exception("unsupported content delta unexpectedly completed");
    }
    catch (BrowserStreamProtocolException error) when (error.Message.Contains("final-message delta"))
    {
        Verify(error.Message.Contains("path=\"/message/content/parts/1\"") &&
            error.Message.Contains("operation=\"append\"") &&
            error.Message.Contains("valueType=" + (nested ? "Array" : "String")) &&
            !error.Message.Contains("private-response-value"),
            "delta exception did not identify the failing leaf without exposing its value: " + error.Message);
    }
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/")),
        "unsupported content delta was silently reconciled");
    Verify(host.Posts == 1, "unsupported content delta replayed the prompt");
}

static async Task TestRecoveryReason(bool project)
{
    var host = new FakeHost { StreamReply = true, Workspace = project, StreamTool = !project };
    await using var integration = NewIntegration(host);
    var activities = new List<IntegrationActivity>();
    var result = await integration.PromptAsync(Chat(activities.Add),
        new PromptRequest(integration.CreateMessageId(), "reconciliation reason", "auto", []));
    Verify(result.MessageId == "assistant-final", "conversation reconciliation failed");
    Verify(activities.Any(a => a.State == "retrieving" && a.Detail ==
        (project ? "Retrieving final response: project ID missing from stream." :
            "Retrieving final response: tool artifacts require reconciliation.")),
        "reconciliation reason missing");
    Verify(host.Calls.Count(c => c.Method == "GET" && c.Path == "/backend-api/conversation/conv-1") == 1,
        "reconciliation did not use exactly one GET");
    Verify(host.Posts == 1, "reconciliation replayed the prompt");
}

static async Task TestUnrelatedMetadataIgnored()
{
    var host = new FakeHost { StreamReply = true, UnrelatedMetadata = true };
    await using var integration = NewIntegration(host);
    var result = await integration.PromptAsync(Chat(),
        new PromptRequest(integration.CreateMessageId(), "unrelated metadata", "auto", []));
    Verify(result.MessageId == "assistant-final" && result.Model == "served-model::thinking-effort=high",
        "nested UI metadata changed the final reply attribution");
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/")),
        "unrelated nested metadata incorrectly triggered tool reconciliation");
    Verify(host.Posts == 1, "unrelated metadata replayed the prompt");
}

static async Task TestReusedDeltaChannel()
{
    var host = new FakeHost { StreamReply = true, ReuseReplyChannel = true };
    await using var integration = NewIntegration(host);
    var result = await integration.PromptAsync(Chat(),
        new PromptRequest(integration.CreateMessageId(), "channel reuse", "auto", []));
    Verify(result.MessageId == "assistant-final" &&
        result.Text == "Hello world! [Example](https://example.org)",
        "a later message on the same delta channel mutated the completed reply");
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/")),
        "unrelated delta channel reuse triggered a conversation read");
    Verify(host.Posts == 1, "channel reuse replayed the prompt");
}

static async Task TestUnrelatedCompletedReply()
{
    var host = new FakeHost { StreamReply = true, UnrelatedReply = true };
    await using var integration = NewIntegration(host);
    try
    {
        await integration.PromptAsync(Chat(),
            new PromptRequest(integration.CreateMessageId(), "unrelated reply", "auto", []));
        throw new Exception("unrelated response unexpectedly completed");
    }
    catch (BrowserStreamProtocolException error) when (error.Message.Contains("belonging to the submitted turn")) { }
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/")),
        "unrelated completed reply was silently reconciled");
    Verify(host.Posts == 1, "unrelated completed reply replayed the prompt");
}

static async Task TestStreamWithAnalysisCompletesWithoutRead(bool followUp)
{
    var host = new FakeHost { StreamReply = true, StreamAnalysis = true };
    await using var integration = NewIntegration(host);
    var activities = new List<IntegrationActivity>();
    var result = await integration.PromptAsync(Chat(activities.Add, continuation: followUp),
        new PromptRequest(integration.CreateMessageId(), "hello with analysis", "auto", []));
    Verify(result.MessageId == "assistant-final", "analysis-bearing stream selected the wrong assistant reply");
    Verify(result.Text == "Hello world! [Example](https://example.org)", "analysis-bearing stream lost final text");
    Verify(result.Model == "served-model::thinking-effort=high", "analysis-bearing stream lost model metadata");
    Verify(activities.Any(a => a.State == "thinking") && activities.Any(a => a.State == "responding") &&
        activities.Any(a => a.State == "completed" && a.Detail?.Contains("reasoning 3.5s") == true),
        "reasoning or completion activity lost");
    Verify(!host.Calls.Any(c => c.Method == "GET" && c.Path.StartsWith("/backend-api/conversation/", StringComparison.Ordinal)),
        "analysis-bearing complete stream triggered a conversation read");
    Verify(host.Posts == 1, "analysis-bearing stream replayed the prompt");
}

static async Task TestPatchedStreamVisibilityRevalidated()
{
    var host = new FakeHost { StreamReply = true, HideStreamReplyViaPatch = true };
    await using var integration = NewIntegration(host);
    var activities = new List<IntegrationActivity>();
    var result = await integration.PromptAsync(Chat(activities.Add),
        new PromptRequest(integration.CreateMessageId(), "hello with patched visibility", "auto", []));
    Verify(result.Text.Contains("[Example](https://example.org)", StringComparison.Ordinal),
        "a hidden streamed assistant node was returned as the visible reply");
    Verify(host.Calls.Count(c => c.Method == "GET" && c.Path == "/backend-api/conversation/conv-1") == 1,
        "patched visibility was not reconciled against the authoritative conversation");
    Verify(activities.Any(a => a.State == "retrieving" &&
        a.Detail == "Retrieving final response: final reply is not visible."),
        "visibility reconciliation reason missing");
    Verify(host.Posts == 1, "patched visibility reconciliation replayed the prompt");
}

static async Task TestPerTurnModelSelection()
{
    var host = new FakeHost { StreamReply = true };
    await using var integration = NewIntegration(host);
    async Task Send(string model)
    {
        await integration.PromptAsync(Chat(),
            new PromptRequest(integration.CreateMessageId(), "hello", model, []));
    }

    await Send("thinking::thinking-effort=high");
    await Send("thinking::thinking-effort=high");
    await Send("thinking::thinking-effort=low");
    await Send("thinking::thinking-effort=high");
    await Send("auto");
    await Send("thinking::thinking-effort=high");
    host.AccountMarker = "other-account";
    await Send("thinking::thinking-effort=high");

    Verify(host.Posts == 7 && !host.Calls.Any(c => c.Method == "PATCH"),
        "turns must not mutate account preferences");
    var expectedModels = new[] { "thinking", "thinking", "thinking", "thinking", "auto", "thinking", "thinking" };
    string?[] expectedEfforts = ["high", "high", "low", "high", null, "high", "high"];
    var turns = host.Calls.Where(c => c.Stream).ToArray();
    Verify(turns.Length == expectedModels.Length, "unexpected turn count");
    for (var i = 0; i < turns.Length; i++)
    {
        using var payload = JsonDocument.Parse(turns[i].Body!);
        Verify(payload.RootElement.GetProperty("model").GetString() == expectedModels[i] &&
            (payload.RootElement.TryGetProperty("thinking_effort", out var effort)
                ? effort.GetString() : null) == expectedEfforts[i], "turn selection changed");
    }
}

static async Task TestOverlappingModelSelections()
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var host = new FakeHost { StreamReply = true };
    await using var integration = NewIntegration(host, new IntegrationLimits { MaxParallel = 2 });
    var instantId = integration.CreateMessageId();
    host.BeforeStream = (request, token) =>
    {
        if (request.TurnMessageId != instantId)
            return Task.CompletedTask;
        started.SetResult();
        return release.Task.WaitAsync(token);
    };

    var instant = integration.PromptAsync(Chat(id: "instant-chat"),
        new PromptRequest(instantId, "first", "instant", []), timeout.Token);
    try
    {
        await started.Task.WaitAsync(timeout.Token);
        for (var turn = 0; turn < 2; turn++)
            await integration.PromptAsync(Chat(id: "thinking-chat"),
                new PromptRequest(integration.CreateMessageId(), "second", "thinking::thinking-effort=high", []),
                timeout.Token);
        Verify(!instant.IsCompleted, "different models must be able to overlap");
    }
    finally
    {
        release.TrySetResult();
        await instant;
    }

    Verify(host.Posts == 3 && !host.Calls.Any(c => c.Method == "PATCH"),
        "parallel turns must not mutate account preferences");
    foreach (var request in host.Calls.Where(c => c.Stream))
    {
        using var payload = JsonDocument.Parse(request.Body!);
        var first = request.TurnMessageId == instantId;
        Verify(payload.RootElement.GetProperty("model").GetString() == (first ? "instant" : "thinking") &&
            payload.RootElement.TryGetProperty("thinking_effort", out var effort) == !first &&
            (first || effort.GetString() == "high"), "parallel turns mixed their model or effort payloads");
    }
}

static async Task TestSingleRecoveryRead(bool rateLimited)
{
    var host = new FakeHost { StreamReply = true, IncompleteStream = !rateLimited, HideStreamReply = rateLimited,
        IncompleteRecovery = !rateLimited, RateLimitedRecovery = rateLimited };
    await using var integration = NewIntegration(host);
    var activities = new List<IntegrationActivity>();
    try
    {
        await integration.PromptWithRecoveryAsync(Chat(activities.Add),
            new PromptRequest(integration.CreateMessageId(), "hello typed protocol", "auto", []));
        throw new Exception("incomplete recovery unexpectedly succeeded");
    }
    catch (IntegrationHttpException error) when (rateLimited && error.StatusCode == HttpStatusCode.TooManyRequests)
    {
    }
    catch (InvalidOperationException error) when (!rateLimited &&
        error.Message.Contains("did not return a completed reply", StringComparison.Ordinal))
    {
    }
    Verify(host.Calls.Count(c => c.Method == "GET" && c.Path == "/backend-api/conversation/conv-1") == 1,
        "incomplete stream triggered multiple recovery reads");
    Verify(activities.Any(a => a.State == "retrieving" && a.Detail ==
        (rateLimited ? "Retrieving final response: final reply was retracted." :
            "Retrieving final response: final reply status is not finished_successfully.")),
        "failed reconciliation reason missing");
    Verify(host.Posts == 1, "incomplete stream replayed the prompt");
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

static async Task TestInaccessibleContinuationRestoration(bool temporaryChat = false)
{
    var host = new FakeHost { InaccessibleFirst = true, TemporaryChat = temporaryChat };
    await using var integration = NewIntegration(host, new IntegrationLimits { MaxParallel = 1 });
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    var now = DateTimeOffset.UtcNow;
    var history = new ChatMessage[] {
        new("old-user", "account", "user", "older question", true, now.AddMinutes(-2)),
        new("old-answer", "account", "assistant", "older answer", true, now.AddMinutes(-1))
    };
    var activities = new List<IntegrationActivity>();
    var chat = new ChatContext("chat", "account", "stale-conversation",
        (_, _, _, token) => Task.FromResult<IReadOnlyList<ChatMessage>>(history),
        remoteParentMessageId: "old-parent", reportActivity: activities.Add);
    var result = await integration.PromptWithRecoveryAsync(chat,
        new PromptRequest(integration.CreateMessageId(), "current question", null, []), timeout.Token);
    Verify(result.Text.Contains("Example"), "restoration result missing");
    Verify(host.Posts == 2, "expected the rejected continuation and one restored send");
    Verify(!host.Calls.Any(c => c.Path == "/backend-api/conversation/stale-conversation"),
        "stale conversation was checked before sending");
    Verify(host.SubmittedBody!.Contains("older question") && host.SubmittedBody.Contains("older answer")
        && host.SubmittedBody.Contains("current question"), "restoration omitted history");
    Verify(activities.Count(activity => activity.State == "warning") == 1 &&
        activities.Last().State == "completed", "restoration must warn once and complete normally");
}

static async Task TestGenericSend404DoesNotRestore()
{
    var host = new FakeHost { GenericSend404 = true };
    await using var integration = NewIntegration(host);
    try
    {
        await integration.PromptWithRecoveryAsync(Chat(continuation: true), new PromptRequest(
            integration.CreateMessageId(), "continue conversation", null, []));
        throw new Exception("generic 404 was not propagated");
    }
    catch (IntegrationHttpException error) when (error.StatusCode == HttpStatusCode.NotFound) { }
    Verify(host.Posts == 1 && !host.Calls.Any(c => c.Path == "/backend-api/conversation/conv-1"),
        "generic 404 caused an extra send or a conversation read");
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
    var activities = new List<IntegrationActivity>();
    var result = await integration.PromptAsync(Chat(activities.Add), new PromptRequest(
        integration.CreateMessageId(), "recover after id", null, []));
    Verify(host.Posts == 1, "stream interruption replayed the POST");
    Verify(result.MessageId == "assistant-final", "conversation was not reconciled");
    Verify(activities.Any(a => a.State == "retrieving" &&
        a.Detail == "Retrieving final response: stream interrupted (InvalidOperationException)."),
        "stream interruption reason missing");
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

static ChatGptAccountIntegration NewIntegration(FakeHost host, IntegrationLimits? limits = null) =>
    new(new IntegrationConnection("account", "Account", "chatgpt-web-account",
        new ChatGptAccountSettings { Workspace = host.Workspace ? "Test" : null, TemporaryChat = host.TemporaryChat }, limits), host);

static ChatContext Chat(Action<IntegrationActivity>? report = null, bool continuation = false, string id = "chat") =>
    new(id, "account", continuation ? "conv-1" : null,
        (_, _, _, _) => Task.FromResult<IReadOnlyList<ChatMessage>>([]),
        remoteParentMessageId: continuation ? "previous" : null, reportActivity: report);

static void Verify(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class FakeHost : IBrowserIntegrationHost
{
    public int BrowserIdleMinutes => 0;
    public bool InaccessibleFirst, GenericSend404, FailPost, InterruptAfterId,
        AuthorizationPostFailure, NativePrepareFailure, WithFiles, MalformedEvent, MisleadingProcessing,
        SandboxOutput, SandboxFailure, ConflictingAssistantModels, MissingFinalMetadata, HiddenStreamMetadata, HiddenStreamIsHidden, HiddenStreamIsZeroWeight, UserStreamMetadata;
    public string? DownloadPath, SubmittedBody, SubmittedMessageId, SubmittedNativeHook;
    public string? HistoryMessageId;
    public string AccountMarker = "test-account";
    public string StreamConversationId = "conv-1";
    public bool StreamReply, StreamAnalysis, HideStreamReplyViaPatch, IncompleteStream, HideStreamReply, IncompleteRecovery, RateLimitedRecovery;
    public bool Workspace, TemporaryChat, UnsupportedContentDelta, NestedUnsupportedDelta, StreamTool, UnrelatedReply, ReuseReplyChannel, UnrelatedMetadata;
    public string? StreamProjectId;
    public Func<HttpTransportRequest, CancellationToken, Task>? BeforeStream;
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
    public IChatBrowserTransport ForContext(string chatId, bool ephemeral, string historyMessageId)
    {
        host.HistoryMessageId = historyMessageId;
        return this;
    }
    public Task<string?> EnsureAuthorizedAsync(bool interactive, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(host.AccountMarker);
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

    public async Task<TResult> InvokeWithEventsAsync<TResult>(string operation,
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
        if (host.GenericSend404)
            return await Result<TResult>(new HttpTransportResponse(404, ""));
        if (host.InaccessibleFirst && parsed.RootElement.TryGetProperty("conversation_id", out var conversation) &&
            conversation.GetString() == "stale-conversation")
            return await Result<TResult>(new HttpTransportResponse(404, "", ProviderCode: "conversation_inaccessible"));
        Verify(req.Stream && req.Path == "/backend-api/f/conversation" &&
            req.NativeHook == "chatgptTurn", "wrong stream transport mapping");
        Verify(req.TurnMessageId == parsed.RootElement.GetProperty("messages")[0]
            .GetProperty("id").GetString(), "stream Stop message id differs from payload id");
        using var native = JsonDocument.Parse(JsonSerializer.Serialize(req.NativeArgs, Json));
        var prepared = native.RootElement.GetProperty("prepare");
        if (!host.TemporaryChat)
        {
            Verify(!native.RootElement.GetProperty("temporaryChat").GetBoolean(), "Regular native URL hook changed");
            foreach (var payload in new[] { prepared, parsed.RootElement })
                Verify(!payload.TryGetProperty("history_and_training_disabled", out _) && !payload.TryGetProperty("is_do_not_remember", out _) && !payload.TryGetProperty("temporary_chat_requests_personalization", out _), "Regular request unexpectedly used temporary flags");
        }
        Verify(prepared.GetProperty("model").GetString() == parsed.RootElement.GetProperty("model").GetString(),
            "prepare model differs from submitted model");
        Verify((prepared.TryGetProperty("thinking_effort", out var preparedEffort) ? preparedEffort.GetString() : null) ==
            (parsed.RootElement.TryGetProperty("thinking_effort", out var submittedEffort) ? submittedEffort.GetString() : null),
            "prepare effort differs from submitted effort");
        Verify(native.RootElement.GetProperty("accountMarker").GetString() == host.AccountMarker,
            "turn did not preserve the authorized account marker");
        if (host.WithFiles) {
            var prepare = JsonSerializer.Serialize(req.NativeArgs, Json);
            Verify(prepare.Contains("partial_query") && !prepare.Contains("image_asset_pointer"),
                "prepare payload must omit binary image pointers");
        }

        if (host.BeforeStream is not null)
            await host.BeforeStream(req, cancellationToken);
        void Event(string text) => reportEvent(JsonSerializer.SerializeToElement(text));
        Event(JsonSerializer.Serialize(new {
            type = "message_marker", marker = "cot_token", conversation_id = host.StreamConversationId
        }, Json));
        if (host.HiddenStreamMetadata) Event(JsonSerializer.Serialize(new { v = new { message = new { author = new { role = "assistant" }, weight = host.HiddenStreamIsZeroWeight ? 0 : 1, metadata = new { model_slug = "early-stream-model", thinking_effort = "minimal", is_visually_hidden_from_conversation = host.HiddenStreamIsHidden } } } }));
        if (host.UserStreamMetadata) Event(JsonSerializer.Serialize(new { v = new { message = new { author = new { role = "user" }, metadata = new { model_slug = "wrong-user-model", thinking_effort = "minimal" } } } }));
        if (host.StreamAnalysis) Event(JsonSerializer.Serialize(new { v = new { message = new {
            id = "analysis-stream", author = new { role = "assistant" }, channel = "analysis",
            status = "finished_successfully",
            content = new { content_type = "text", parts = new[] { "ignored provider diagnostic text" } }
        } } }));
        if (host.UnrelatedMetadata)
            Event("""{"v":{"message":{"author":{"role":"system"},"metadata":{"model_dil_v2":{"metadata":{"tool_name":"unrelated_ui","model_slug":"not-served"}}}}}}""");
        if (host.MalformedEvent)
            Event("{malformed-json");
        Event("""{"type":"message_marker","marker":"final_channel_token"}""");
        Event("""{"v":{"message":{"author":{"role":"assistant"},"metadata":{"model_slug":"served-model","thinking_effort":"high","reasoning_start_time":100.25,"reasoning_end_time":103.75}}}}""");
        if (host.StreamReply)
        {
            // Sanitized structural reconstruction of the live captures: hidden
            // turn ancestry, optional recap, indirect final parent, omitted
            // delta fields and provider UI metadata patches.
            Event(JsonSerializer.Serialize(new { p = "", o = "add", c = 0, v = new { message = new {
                id = "hidden-system", author = new { role = "system" },
                content = new { content_type = "text", parts = new[] { "hidden" } },
                metadata = new { parent_id = req.TurnMessageId, is_visually_hidden_from_conversation = true }
            } } }));
            Event(JsonSerializer.Serialize(new { p = "", o = "add", c = 1, v = new { message = new {
                id = "hidden-context", author = new { role = "system" },
                content = new { content_type = "model_editable_context" },
                metadata = new { parent_id = "hidden-system", is_visually_hidden_from_conversation = true }
            } } }));
            if (host.StreamAnalysis)
                Event(JsonSerializer.Serialize(new { p = "", o = "add", c = 2, v = new { message = new {
                    id = "recap", author = new { role = "assistant" }, channel = (string?)null,
                    status = "finished_successfully", end_turn = false, weight = 1,
                    recipient = "all", content = new { content_type = "reasoning_recap", content = "Worked briefly" },
                    metadata = new { parent_id = "hidden-context", streaming_parent_id = req.TurnMessageId }
                } } }));
            var parent = host.UnrelatedReply ? "unrelated" : host.StreamAnalysis ? "recap" : "hidden-context";
            Event(JsonSerializer.Serialize(new { p = "", o = "add", c = 3, v = new { message = new {
                id = "assistant-final", author = new { role = "assistant" }, channel = "final",
                status = "in_progress", content = new { content_type = "text", parts = new[] { "" } },
                metadata = new { parent_id = parent, streaming_parent_id = host.UnrelatedReply ? "unrelated" :
                    host.StreamAnalysis ? "recap" : req.TurnMessageId, model_slug = "served-model",
                    thinking_effort = "high", gizmo_id = host.StreamProjectId }
            } } }));
            Event("""{"p":"/message/content/parts/0","o":"append","v":"Hello"}""");
            Event("""{"v":" world"}""");
            if (host.UnsupportedContentDelta)
                Event(host.NestedUnsupportedDelta
                    ? """{"o":"patch","v":[{"p":"/message/content/parts/1","o":"append","v":["private-response-value"]}]}"""
                    : """{"p":"/message/content/parts/1","o":"append","v":"private-response-value"}""");
            if (host.StreamTool)
                Event("""{"p":"/message/metadata","o":"append","v":{"tool_name":"web.run","tool_invoked":true}}""");
            if (!host.IncompleteStream)
            {
                Event("""
                    {"o":"patch","v":[
                        {"p":"/message/content/parts/0","o":"append","v":"! \uE200cite\uE202turn0search0\uE201"},
                        {"p":"/message/metadata/model_dil_v2/constants","o":"append","v":{"0":"Hello world!"}},
                        {"p":"/message/metadata/model_dil_v2/fallbackMarkdown","o":"append","v":"!"},
                        {"p":"/message/metadata/content_references","o":"add","v":[]}
                    ]}
                    """);
                Event("""
                    {"v":[
                        {"p":"/message/metadata/content_references","o":"append","v":[{"matched_text":"\uE200cite\uE202turn0search0\uE201","alt":"[Example](https://example.org)"}]},
                        {"p":"/message/status","o":"replace","v":"finished_successfully"},
                        {"p":"/message/end_turn","o":"replace","v":true},
                        {"p":"/message/metadata","o":"append","v":{"can_save":true,"is_complete":true,"finish_details":{"type":"stop"}}}
                    ]}
                    """);
                Event("""{"p":"/message/metadata/conversation_followup_suggestions_eligible","o":"replace","v":true}""");
            }
            if (host.HideStreamReplyViaPatch)
                Event("""{"p":"/message/metadata/is_visually_hidden_from_conversation","o":"add","v":true}""");
            if (host.HideStreamReply)
                Event("""{"p":"","o":"add","c":3,"v":{"message":{"id":"assistant-final","author":{"role":"assistant"},"weight":0}}}""");
            if (host.ReuseReplyChannel)
            {
                Event("""{"p":"","o":"add","c":3,"v":{"message":{"id":"later-system","author":{"role":"system"},"content":{"content_type":"text","parts":[""]}}}}""");
                Event("""{"p":"/message/content/parts/0","o":"append","v":"must not appear in reply"}""");
            }
            if (!host.IncompleteStream)
                Event("""{"type":"message_stream_complete"}""");
        }
        if (host.InterruptAfterId)
            throw new InvalidOperationException("Stream interrupted after conversation id.");
        return await Result<TResult>(new HttpTransportResponse(200, "", "text/event-stream"));
    }

    private HttpTransportResponse Http(HttpTransportRequest req)
    {
        var path = req.Path;
        if (path.StartsWith("/backend-api/gizmos/snorlax/sidebar", StringComparison.Ordinal))
            return new(200, """{"items":[{"gizmo":{"id":"g-p-test","display":{"name":"Test"}}}]}""");
        if (path == "/backend-api/conversation/init")
            return new(200, """{}""");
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
        {
            if (host.RateLimitedRecovery)
                return new(429, "", RetryAfterMs: 2000);
            return new(200, host.IncompleteRecovery ? """{"mapping":{}}""" : CompleteConversation(),
                "application/json");
        }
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
            content = new { content_type = "text", parts = host.StreamAnalysis ? new[] { "ignored provider diagnostic text" } : Array.Empty<string>() },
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
            conversation_id = "conv-1", gizmo_id = host.Workspace ? "g-p-test" : null,
            current_node = host.ConflictingAssistantModels ? "assistant-zero-weight" : "assistant-final",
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
