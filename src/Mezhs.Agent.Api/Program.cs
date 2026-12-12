using System.Globalization;
using System.Text;
using Mezhs;
using Mezhs.Agent;
using Mezhs.Api.Contracts;
using Mezhs.Agent.Commands;
using Mezhs.Agent.Configuration;
using Mezhs.Agent.Models;
using Mezhs.Agent.Persistence;
using Mezhs.Agent.Policy;
using Mezhs.Agent.Services;
using Mezhs.Api.Contracts.RichUi;
using Mezhs.Api.RichUi;
using Mezhs.Configuration;
using Mezhs.Console.Executor;
using Mezhs.Services;

var configPath = ConfigPath.FindWithOverride(args, "agent.yaml");
var coreConfigPath = ConfigPath.FindWithOverride(args, "mezhs.yaml", "--mezhs-config");
MezhsOptions.Initialize(coreConfigPath);
AgentOptions.Initialize(configPath);
InstructionsConfiguration.Initialize(configPath);
var policies = new PolicyRegistry(AgentOptions.Policies, InstructionsConfiguration.Texts);
var workspace = AgentOptions.Workspace.FullName;
var agentStorage = AgentOptions.AgentStorage;
var executorStorage = Path.Combine(
    Path.GetDirectoryName(agentStorage) ?? Environment.CurrentDirectory,
    "executor.sqlite");

var builder = WebApplication.CreateBuilder(args);
builder.AddMezhsApi(AgentOptions.Server.Listen);
builder.Services.AddSingleton(Registry.RichTags);
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
    policy.SetIsOriginAllowed(origin =>
            Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback)
        .AllowAnyHeader()
        .AllowAnyMethod()));
builder.Services.AddExceptionHandler<AgentApiExceptionHandler>();
builder.Services.AddSingleton(policies);
builder.Services.AddSingleton(_ => new ExecutorService(executorStorage));
builder.Services.AddSingleton(_ => new AgentStore(agentStorage));
builder.Services.AddSingleton<AgentRecoveryState>();
builder.Services.AddSingleton<PolicyEvaluationService>();
builder.Services.AddSingleton<AgentPromptBuilder>();
builder.Services.AddSingleton<CommandBatchAdapter>();
builder.Services.AddSingleton(services => new Shell(services.GetRequiredService<ExecutorService>(), workspace));
builder.Services.AddSingleton(services => new AgentAttachmentStaging(services.GetRequiredService<AgentStore>(), services.GetRequiredService<FileStore>(), services.GetRequiredService<IntegrationRegistry>(), workspace));
builder.Services.AddSingleton<Interpreter>();
builder.Services.AddSingleton<AgentDebugLogBuilder>();
builder.Services.AddSingleton<AgentWorker>();
builder.Services.AddHostedService<AgentWorker>(
    services => services.GetRequiredService<AgentWorker>());
builder.Services.AddSingleton<AgentService>();
builder.Services.AddSingleton<AgentModelRetry>();

var app = builder.Build();
app.UseMezhsApi();
app.UseCors();

var store = app.Services.GetRequiredService<AgentStore>();
store.Initialize();
app.Services.GetRequiredService<AgentRecoveryState>().Prepare();

app.MapGet("/", () => Results.Ok(new
{
    name = "MEŽS Agent",
    version = 1,
    endpoints = new[]
    {
        "/v1/connections",
        "/v1/messages",
        "/v1/chats",
        "/v1/categories",
        "/v1/files",
        "/v1/policies",
        "/v1/agent-chats",
        "/v1/executions",
        "/v1/diagnostics/connections/{connectionId}/browser/{operation}"
    }
}));
app.MapMezhsApi(deleteChats: app.Services.GetRequiredService<AgentService>().DeleteChatsAsync);

app.MapGet("/v1/policies", (PolicyRegistry policies) =>
    Results.Ok(policies.GetViews()));

app.MapGet("/v1/policies/{policyId}", (
    string policyId,
    PolicyRegistry policies) =>
    Results.Ok(policies.GetView(policyId)));

app.MapGet("/v1/agent-chats", (
    AgentStore agentStore,
    ChatStore chatStore,
    AgentWorker worker,
    MessageService messages) =>
{
    var statuses = agentStore.GetLatestAgentStatuses();
    return Results.Ok(agentStore.GetAgentChats()
        .Select(record => ToView(record, agentStore, chatStore, worker, messages, statuses))
        .ToArray());
});

app.MapGet("/v1/agent-chats/{chatId}", (
    string chatId,
    AgentStore agentStore,
    ChatStore chatStore,
    AgentWorker worker,
    MessageService messages) =>
{
    var chat = agentStore.GetAgentChat(chatId);
    return chat is null
        ? Results.NotFound(new { error = $"Agent chat '{chatId}' was not found." })
        : Results.Ok(ToView(chat, agentStore, chatStore, worker, messages));
});

app.MapPatch("/v1/agent-chats/{chatId}", (
    string chatId,
    UpdateAgentChatRequest request,
    AgentService agents,
    AgentStore agentStore,
    ChatStore chatStore,
    AgentWorker worker,
    MessageService messages) =>
{
    var chat = agents.SetPaused(chatId, request.Paused);
    return Results.Ok(ToView(chat, agentStore, chatStore, worker, messages));
});

app.MapGet("/v1/agent-chats/{chatId}/messages", (
    string chatId,
    AgentStore agentStore,
    ChatService chats,
    CommandBatchAdapter parser) =>
{
    if (agentStore.GetAgentChat(chatId) is null)
        return Results.NotFound(new { error = $"Agent chat '{chatId}' was not found." });
    return Results.Ok(chats.GetMessages(chatId)
        .Select(message => AgentApiMapper.ToView(message, parser)));
});

app.MapGet("/v1/agent-chats/{chatId}/runtime", (
    string chatId,
    AgentStore agentStore,
    ChatStore chatStore,
    ExecutorService executorService,
    AgentModelRetry modelRetry) =>
{
    if (agentStore.GetAgentChat(chatId) is null)
        return Results.NotFound(new { error = $"Agent chat '{chatId}' was not found." });

    var messages = chatStore.GetRuntimeState(chatId);
    var active = messages.ActiveMessage is null
        ? null
        : new AgentMessageRuntimeView(
            messages.ActiveMessage.MessageId,
            messages.ActiveMessage.Status.ToString(),
            messages.ActiveMessage.Activity,
            messages.ActiveMessage.ActivityDetail,
            messages.ActiveMessage.ActivityAt);
    var executionStates = agentStore.GetExecutionStates(chatId);
    var agentExecutions = executionStates.Select(state => new AgentExecutionRuntimeView(
            state.ExecutionId,
            AgentExecutionKind.Agent.ToString(),
            state.Status.ToString(),
            state.Status.IsTerminal(),
            state.CompletedAt,
            RestartedAsId: null));
    var shellExecutions = executorService.ListStates(chatId)
        .Select(state => new AgentExecutionRuntimeView(
            state.Id.ToString(CultureInfo.InvariantCulture),
            AgentExecutionKind.Shell.ToString(),
            state.Status.ToString(),
            state.IsTerminal,
            state.CompletedAt,
            state.RestartedAsId?.ToString(CultureInfo.InvariantCulture)));

    return Results.Ok(new AgentChatRuntimeView(
        messages.MessageCount,
        messages.LatestMessageId,
        messages.LatestMessageStatus?.ToString(),
        active,
        agentExecutions.Concat(shellExecutions).ToArray(),
        modelRetry.GetModelRetry(chatId, executionStates)));
});

app.MapGet("/v1/agent-chats/{chatId}/executions", (
    string chatId,
    AgentStore agentStore,
    ExecutorService executorService) =>
{
    if (agentStore.GetAgentChat(chatId) is null)
        return Results.NotFound(new { error = $"Agent chat '{chatId}' was not found." });
    return Results.Ok(GetExecutionViews(agentStore, executorService, chatId));
});

app.MapGet("/v1/agent-chats/{chatId}/debug-log", (
    string chatId,
    AgentDebugLogBuilder logs) =>
{
    var content = logs.Build(chatId);
    var fileName = $"mezhs-agent-{SafeFilePart(chatId)}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.log";
    return Results.File(
        Encoding.UTF8.GetBytes(content),
        "text/plain; charset=utf-8",
        fileName);
});

app.MapPost("/v1/executions", (
    CreateExecutionRequest request,
    AgentService agents) =>
{
    var execution = agents.Start(request);
    return Results.Accepted(
        $"/v1/executions/{execution.ExecutionId}",
        AgentApiMapper.ToView(execution));
});

app.MapGet("/v1/executions", (
    string? chatId,
    AgentStore agentStore,
    ExecutorService executorService) =>
    Results.Ok(GetExecutionViews(agentStore, executorService, chatId)));

app.MapGet("/v1/executions/{executionId}", (
    string executionId,
    AgentStore agentStore,
    ExecutorService executorService) =>
{
    if (int.TryParse(executionId, NumberStyles.None, CultureInfo.InvariantCulture, out var executorId))
        return Results.Ok(AgentApiMapper.ToView(executorService.Get(executorId)));

    var execution = agentStore.GetExecution(executionId);
    return execution is null || execution.Kind != AgentExecutionKind.Agent
        ? Results.NotFound(new { error = $"Execution '{executionId}' was not found." })
        : Results.Ok(AgentApiMapper.ToView(execution));
});

app.MapPost("/v1/executions/{executionId}/cancel", (
    string executionId,
    AgentWorker worker) =>
{
    if (int.TryParse(executionId, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        return Results.BadRequest(new { error = "Shell Executor executions use /kill; only root Agent executions use /cancel." });
    return Results.Ok(AgentApiMapper.ToView(worker.Cancel(executionId)));
});

app.MapPost("/v1/executions/{executionId}/messages/{messageId}/retry", (
    string executionId, string messageId, AgentModelRetry modelRetry) =>
{
    var execution = modelRetry.RetryModelTurn(executionId, messageId);
    return Results.Accepted($"/v1/executions/{execution.ExecutionId}", AgentApiMapper.ToView(execution));
});

app.MapPost("/v1/executions/{executionId}/kill", (
    string executionId,
    ExecutorService executorService) =>
{
    if (!int.TryParse(executionId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        return Results.BadRequest(new { error = "Only shell Executor executions can be killed through this endpoint." });
    return Results.Ok(AgentApiMapper.ToView(executorService.Kill(id)));
});

app.MapPost("/v1/executions/{executionId}/restart", (
    string executionId,
    ExecutorService executorService) =>
{
    if (!int.TryParse(executionId, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        return Results.BadRequest(new { error = "Only shell Executor executions can be restarted through this endpoint." });
    var replacementId = executorService.Restart(id);
    return Results.Accepted(
        $"/v1/executions/{replacementId}",
        AgentApiMapper.ToView(executorService.Get(replacementId)));
});

Console.WriteLine($"MEŽS Agent config: {configPath}");
Console.WriteLine($"MEŽS Core config: {coreConfigPath}");
Console.WriteLine($"MEŽS Agent listening: {AgentOptions.Server.Listen}");
Console.WriteLine($"MEŽS Agent workspace: {workspace}");
Console.WriteLine($"MEŽS Executor storage: {executorStorage}");
await app.RunAsync();

static IReadOnlyList<AgentExecutionView> GetExecutionViews(
    AgentStore store,
    ExecutorService executor,
    string? chatId)
{
    var agents = store.GetExecutions(chatId)
        .Where(execution => execution.Kind == AgentExecutionKind.Agent)
        .Select(AgentApiMapper.ToView);
    var shells = executor.List(chatId)
        .Select(AgentApiMapper.ToView);
    return agents.Concat(shells)
        .OrderByDescending(execution => execution.CreatedAt)
        .ThenByDescending(execution => execution.ExecutionId, StringComparer.Ordinal)
        .ToArray();
}

static AgentChatView ToView(
    AgentChatRecord record,
    AgentStore store,
    ChatStore chats,
    AgentWorker worker,
    MessageService messages,
    IReadOnlyDictionary<string, AgentChatExecutionStatus>? statuses = null)
{
    statuses ??= store.GetLatestAgentStatuses();
    var chat = chats.TryGetListState(record.ChatId);
    var core = chats.GetChat(record.ChatId);
    var lastActivity = core?.UpdatedAt > record.UpdatedAt ? core.UpdatedAt : record.UpdatedAt;
    var firstTask = store.GetFirstRootExecutionRequest(record.ChatId);
    var latestStatus = statuses.GetValueOrDefault(record.ChatId);
    var savedTitle = core?.Title;
    var effectiveStatus = latestStatus?.Status;
    string? admissionWaitReason = null;
    int? admissionMaxParallel = null;
    if (string.Equals(effectiveStatus, nameof(AgentExecutionStatus.Running), StringComparison.Ordinal) &&
        latestStatus is not null &&
        worker.TryGetActiveModelMessage(latestStatus.ExecutionId, out var messageId) &&
        chats.GetMessage(messageId) is { Status: MessageStatus.Running } activeMessage &&
        string.Equals(activeMessage.ChatId, record.ChatId, StringComparison.OrdinalIgnoreCase))
    {
        var admission = messages.GetAdmissionWait(messageId, activeMessage.ConnectionId);
        if (admission is { } blocked)
        {
            effectiveStatus = "Waiting";
            admissionWaitReason = blocked.Reason.ToString();
            admissionMaxParallel = blocked.MaxParallel;
        }
    }
    return new AgentChatView(
        record.ChatId,
        record.PolicyId,
        record.OriginSource,
        record.OriginReference,
        record.Paused,
        !string.IsNullOrWhiteSpace(savedTitle)
            ? savedTitle
            : firstTask is null ? chat?.Title : ChatStore.GetTitleFromPrompt(firstTask),
        chat?.ConnectionId,
        record.CreatedAt,
        lastActivity,
        core?.CategoryId,
        effectiveStatus,
        latestStatus?.ExecutionId,
        admissionWaitReason,
        admissionMaxParallel);
}

static string SafeFilePart(string value)
{
    var invalid = Path.GetInvalidFileNameChars().ToHashSet();
    var result = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
    return string.IsNullOrWhiteSpace(result) ? "chat" : result;
}
