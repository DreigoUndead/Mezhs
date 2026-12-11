$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
function Read([string]$path) { Get-Content (Join-Path $root $path) -Raw }
function Assert([bool]$condition, [string]$message) { if (-not $condition) { throw $message } }

$program = Read "src/Mezhs.Agent.Api/Program.cs"
$config = Read "src/Mezhs.Agent.Api/Configuration/AgentOptions.cs"
$coreConfig = Read "src/Mezhs.Api/Configuration/MezhsOptions.cs"
$options = Read "src/Mezhs.Agent.Api/Configuration/AgentOptions.cs"
$worker = Read "src/Mezhs.Agent.Api/Services/AgentWorker.cs"
$recovery = Read "src/Mezhs.Agent.Api/Services/AgentRecoveryState.cs"
$shell = Read "src/Mezhs.Agent.Api/Commands/Shell.cs"
$store = Read "src/Mezhs.Agent.Api/Persistence/AgentStore.cs"
$models = Read "src/Mezhs.Agent.Api/Models/AgentModels.cs"
$mapper = Read "src/Mezhs.Agent.Api/Models/AgentApiMapper.cs"
$policyContext = Read "src/Mezhs.Agent.Api/Policy/PolicyContext.cs"
$policyModels = Read "src/Mezhs.Agent.Api/Policy/PolicyModels.cs"
$policyDecoder = Read "src/Mezhs.Agent.Api/Policy/PolicyDecoder.cs"
$evaluation = Read "src/Mezhs.Agent.Api/Policy/PolicyEvaluationService.cs"
$agentService = Read "src/Mezhs.Agent.Api/Services/AgentService.cs"
$agentClient = Read "src/Mezhs.Agent.Api.Client/AgentApiClient.cs"
$agentProject = Read "src/Mezhs.Agent.Api/Mezhs.Agent.Api.csproj"
$coreComposition = Read "src/Mezhs.Api/MezhsApi.cs"
$agentWebHost = Read "src/Mezhs.Agent.Web/Program.cs"
$agentWebApp = Read "src/Mezhs.Agent.Web/src/App.tsx"
$chatStore = Read "src/Mezhs.Api/Services/ChatStore.cs"
$executorStore = Read "src/Mezhs.Console.Executor/ExecutorStore.cs"
$executorRunner = Read "src/Mezhs.Console.Executor/ExecutorRunner.cs"
$executorPlatform = Read "src/Mezhs.Console.Executor/ExecutorPlatform.cs"
$executorService = Read "src/Mezhs.Console.Executor/ExecutorService.cs"
$executorProject = Read "src/Mezhs.Console.Executor/Mezhs.Console.Executor.csproj"
$logSqlProject = Read "src/Mezhs.Console.Log.Sql/Mezhs.Console.Log.Sql.csproj"
$logSql = Read "src/Mezhs.Console.Log.Sql/LogSql.cs"
$solution = Read "Mezhs.sln"
$sqlite = Read "src/Mezhs.Sqlite/SqliteDatabase.cs"
$sharedChat = Read "src/Mezhs.Web.Lib/src/ChatSurface.tsx"
$targetPicker = Read "src/Mezhs.Web.Lib/src/ConnectionModelPicker.tsx"
$resize = Read "src/Mezhs.Web.Lib/src/useAutoResizeTextArea.ts"
$markdown = Read "src/Mezhs.Web.Lib/src/MarkdownContent.tsx"

Assert ($program -notmatch 'AgentApiAuthentication|MEZHS_AGENT_API_KEY|StatusCodes\.Status401Unauthorized') "Decorative bearer authentication still exists in Agent API."
Assert ($program -notmatch 'AllowAnyOrigin') "Agent API exposes unrestricted cross-origin access."
Assert ($program -match 'AddCors' -and $program -match 'UseCors' -and $program -match 'SetIsOriginAllowed' -and $program -match 'uri\.IsLoopback') "Agent API does not restrict browser CORS to loopback origins."
Assert ($program -match 'AddMezhsApi\(AgentOptions\.Server\.Listen\)' -and $program -match 'UseMezhsApi\(\)' -and $program -match 'MapMezhsApi\(deleteChats:') "Agent API is not composed from the reusable MEŽS API foundation."
Assert ($agentProject -match 'Mezhs\.Api\\Mezhs\.Api\.csproj' -and $agentProject -notmatch 'Mezhs\.Api\.Client') "Agent API still consumes the normal API through its HTTP client project."
Assert ($options -match 'public static class AgentOptions' -and $policyModels -notmatch 'class PolicyDefinition|class PolicyCommandsDefinition|class PolicyEnvironmentDefinition|class PolicyCompletionDefinition|class PolicyLimitsDefinition') "Duplicate policy configuration models remain."
Assert ($program -match 'InstructionsConfiguration\.Initialize' -and $program -match 'new PolicyRegistry' -and $program.IndexOf('new PolicyRegistry') -lt $program.IndexOf('WebApplication.CreateBuilder')) "Policy compilation must precede host startup."
Assert ($worker -match 'ChatService' -and $worker -match 'MessageService' -and $worker -notmatch 'MezhsApiClient') "Agent worker still crosses an HTTP boundary instead of using core services directly."
Assert ($agentClient -match ': MezhsApiClient') "Agent API client is not the normal MEŽS client plus Agent-specific operations."
Assert ($coreComposition -match 'MapMezhsApi' -and $coreComposition -match 'AddMezhsApi' -and $coreComposition -match 'UseMezhsApi') "Reusable MEŽS API composition is incomplete."
Assert ($options -notmatch ': MezhsOptions|public static class Transport|public static class Storage|public static .* Extensions' -and $config -notmatch 'coreConnectionIds' -and $config -notmatch 'private static void Validate' -and $coreConfig -notmatch 'private static void Validate' -and $program -match 'MezhsOptions\.Initialize\(coreConfigPath\)' -and $program -match 'AgentOptions\.Initialize\(configPath') "Agent configuration does not independently compose Core MEŽS configuration."
Assert ($agentWebHost -match 'RequireLoopbackUrls' -and $agentWebHost -match 'RequireLoopbackUri' -and $agentWebHost -match 'builder\.WebHost\.UseUrls') "Agent Web does not enforce its loopback listener boundary."
Assert ($agentWebHost -notmatch 'Authorization|Bearer|MEZHS_AGENT_API_KEY') "Agent Web still carries redundant bearer authentication machinery."
Assert ($options -match 'Workspace' -and $options -notmatch 'QueueCapacity|MaxConcurrentExecutions|AgentRuntimeOptions' -and $config -notmatch 'Validate\(options\.Runtime') "Global capacity settings or obsolete runtime configuration remain."
Assert ($options -notmatch 'ManualChats|AgentManualChatOptions' -and
        $program -notmatch 'manual-chat-configs' -and
        $agentClient -notmatch 'ManualChat') "Redundant manual Agent chat configuration/API still exists."
Assert ($policyContext -match 'DefaultModel' -and
        $policyContext -match 'Name => Settings\.Name' -and
        $policyModels -match 'public virtual string\? DefaultModel => NormalizeOptional\(config\.GetMemberValue' -and
        $policyModels -match 'public virtual string Name => NormalizeOptional\(config\.GetMemberValue' -and
        $agentService -match 'policy\.DefaultModel') "Policy-owned names/model defaults are not compiled and applied by Agent."

Assert ($worker -match 'Channel\.CreateBounded<bool>' -and $worker -match 'SignalWork' -and $worker -notmatch 'Channel\.CreateBounded<string>|_queuedCount|_activeCount') "Agent worker still owns execution IDs/state instead of using a wake-only channel."
Assert ($worker -match 'Task\.Run' -and $worker -match '_inFlight' -and $worker -match 'Task\.WhenAll\(remaining\)' -and $worker -match 'SingleReader = true' -and $worker -notmatch 'Enumerable\.Range|MaxConcurrentExecutions|_maxConcurrentExecutions|_chatGates|SemaphoreSlim') "Agent worker must dispatch independently and track all tasks through shutdown."
Assert ($store -match 'TryCreateRootExecution' -and $store -match 'TryClaimNextQueuedExecution' -and $store -match 'RETURNING \*') "SQLite is not the authoritative admission/claim owner for root Agent executions."
Assert ($store -match 'ClaimAgentChat\(\s*string executionId' -and $store -match 'attach\.Transaction = transaction' -and $store -notmatch 'public void AttachChat') "Agent chat ownership and execution chat attachment are not published atomically."
Assert ($store -match 'NOT EXISTS \(' -and $store -match 'active\.ChatId = queued\.ChatId') "Queued same-chat work is not serialized before becoming Running."
Assert ($agentService -match 'TryCreateRootExecution' -and $agentService -match 'SignalWork' -and $agentService -notmatch 'maxOutstandingExecutions|QueueCapacity|MaxConcurrentExecutions|AgentCapacityExceededException' -and $store -notmatch '\$maxOutstanding|COUNT\(\*\).*maxOutstanding') "Durable admission must not reject global outstanding capacity."
Assert ($models -match 'string\? ConnectionId' -and
        $agentService -match 'ResolveConnectionId' -and
        $agentService -match 'request\.ConnectionId' -and
        $agentWebApp -match 'ConnectionModelPicker') "Agent execution targets are still fixed to the policy connection instead of being per-turn generic connection/model selections."
Assert ($models -match 'CancelRequested' -and $store -match 'RequestCancel' -and $store -match 'CompleteCancellation') "Cancellation acknowledgement state is not represented durably."
Assert ($worker -match 'Only root Agent executions can be cancelled directly' -and $worker -match '_executor\.Kill') "Root Agent cancellation does not own cancellation of its active Executor children."

Assert ($shell -match 'executor\.Execute' -and $shell -match 'executor\.WaitAsync' -and $shell -match 'string workspace' -and $shell -match 'executor\.Execute\(commandText, workspace,') "Agent shell commands are not routed through Executor with the configured workspace."
Assert ($shell -notmatch 'ProcessStartInfo|Process\.Start|Kill\(|CancelAfter|GetTempPath|\.cmd"|TryDelete|ShellTerminationException') "Agent shell layer still owns direct process lifecycle mechanics."
Assert ($executorRunner -match 'ProcessStartInfo' -and $executorRunner -match 'platform\.PrepareShell\(execution\.Command\)' -and $executorRunner -match 'RedirectStandardInput = shell\.StandardInput is not null' -and $executorPlatform -match 'PrepareShell\(string command\)') "Executor does not own host shell process creation and platform-specific command delivery."
Assert ($executorRunner -match 'Kill\(entireProcessTree: true\)' -and $executorRunner -match 'TimeoutSeconds') "Executor does not own process-tree termination and timeout."
Assert ($executorRunner -match 'termination was not confirmed|termination could not be confirmed' -and $executorRunner -match 'ExecutionStatus\.Failed') "Executor termination uncertainty can still become a normal terminal success state."
Assert ($executorStore -match 'UX_ExecutorExecutions_AgentCommand' -and $executorStore -match 'TriggerMessageId' -and $executorStore -match 'CommandIndex') "Executor durable command identity/idempotency is missing."
Assert ($program -match '/v1/executions/\{executionId\}/kill' -and $program -match '/v1/executions/\{executionId\}/restart' -and $program -match 'use /kill') "Agent API does not separate root cancel from Executor kill/restart."
Assert ($agentWebApp -match 'Kill' -and $agentWebApp -match 'Restart' -and $agentWebApp -match 'restartedFromId|restartedAsId') "Agent dashboard does not expose Executor lifecycle controls/lineage."
Assert ($agentWebApp -notmatch 'setInterval' -and $agentWebApp -match 'refreshRuntime' -and $agentWebApp -match 'selectedLoadChatRef' -and $agentWebApp -match 'setTimeout\(\(\) => void poll\(\)') "Agent dashboard polling can overlap or still reload full chat state on a fixed interval."
Assert ($program -match '/v1/agent-chats/\{chatId\}/runtime' -and $program -match 'chatStore\.GetRuntimeState' -and $program -match 'GetExecutionStates' -and $program -match 'executorService\.ListStates') "Agent runtime endpoint does not use lightweight state owners."
Assert ($program -notmatch 'messages\.ActiveMessage\.Analysis' -and $agentWebApp -notmatch 'activity\.analysis') "Agent runtime polling still transports the growing model analysis payload."
Assert ($chatStore -match 'GetRuntimeState' -and $chatStore -match 'foreach \(var message in _messages\.Values\)') "Chat runtime polling is not a lightweight in-memory state read."
Assert ($store -match 'GetFirstRootExecutionRequest' -and $store -match 'substr\(Request, 1, 200\)' -and $program -match 'GetFirstRootExecutionRequest\(record\.ChatId\)') "Agent chat list still loads an unbounded execution request just to derive the title."
Assert ($chatStore -match 'TryGetListState' -and $chatStore -match 'GetTitleFromPrompt' -and $chatStore -match 'Math\.Min\(prompt\.Length, 200\)' -and $program -match 'chats\.TryGetListState\(record\.ChatId\)') "Agent chat list still materializes unbounded transcript content for sidebar metadata."
Assert ($executorStore -match 'ListStates' -and $executorStore -match 'SELECT Id, Status, CompletedAt, RestartedAsId') "Executor polling still requires full execution payload reads."

Assert ($sqlite -match 'class SqliteDatabase' -and $sqlite -match 'journal_mode\s*=\s*WAL' -and $sqlite -match 'busy_timeout\s*=' -and $sqlite -match 'Pooling\s*=\s*true' -and $sqlite -match 'EnsureColumn' -and $sqlite -match 'DropColumnIfExists') "Shared SQLite foundation does not own common path/connection/migration mechanics."
Assert ($store -match 'SqliteDatabase _database' -and $store -notmatch 'new SqliteConnectionStringBuilder|private SqliteConnection Open\(') "AgentStore still duplicates SQLite connection ownership."
Assert ($store -match 'RecoverAfterRestart' -and $recovery -match 'store\.RecoverAfterRestart\(\)' -and $recovery -notmatch 'SqliteDatabase|SqliteConnection') "Agent restart recovery is not owned by AgentStore persistence."
Assert ($executorProject -match 'Mezhs.Console.Log.Sql' -and $executorProject -notmatch 'Mezhs.Sqlite') "Executor does not depend on LogSql as its persistence boundary."
Assert ($logSqlProject -match 'Mezhs.Sqlite' -and $logSql -match 'new SqliteDatabase\(_resolve\(file\)\)\.Open\(\)' -and $logSql -notmatch 'SqliteConnectionStringBuilder|journal_mode|busy_timeout') "LogSql bypasses or duplicates the shared SQLite connection foundation."
Assert ($executorStore -match 'LogSql _log' -and $executorStore -match '_log\.Open\(_file\)' -and $executorStore -notmatch 'SqliteDatabase|new SqliteConnectionStringBuilder') "ExecutorStore bypasses LogSql for SQLite access."
Assert ($solution -match 'Mezhs.Console.Log.Shared' -and $solution -match 'Mezhs.Console.Log.Data' -and $solution -match 'Mezhs.Console.Log.Sql') "Log foundation projects are missing from the solution."
Assert ($store -notmatch 'CreateChildExecution|CompleteShell|FailShell|TryMarkRunning|public bool Interrupt') "AgentStore still exposes obsolete shell execution persistence paths."
Assert ($store -notmatch '_writeLock|Cache\s*=\s*SqliteCacheMode\.Shared') "AgentStore still carries obsolete application locking/shared-cache behavior."
Assert ($chatStore -match 'SqliteDatabase' -and $chatStore -match 'MigrationState' -and $chatStore -notmatch 'File.AppendAllText|Directory.Move\(original, staged\)') "Core chat persistence does not use SQLite as durable storage."
Assert ($store -notmatch 'public void BeginChatDeletion|public void CommitChatDeletion|public void ReleaseChatDeletion|public IReadOnlyList<AgentChatDeletionGuard> GetDeletionGuards') "Retired Agent deletion guard protocol is still callable."
Assert ($agentService -match 'store\.RemoveChatData' -and $agentService -match 'chats\.DeleteChats' -and $agentService -notmatch 'WaitForChatStopAsync' -and $agentService -notmatch 'ExecutorService|executor\.|BlockChats|Reconcile\(') "Chat deletion crosses Executor ownership or does not preserve Agent-first/Core-second storage commits."
Assert ($worker -match 'public ExecutionRecord Cancel' -and $worker -notmatch 'StopChatExecutions|BeginChatDeletion|EndChatDeletion|_deletingChats' -and $agentService -match 'worker\.Cancel\(execution\.ExecutionId\)') 'Agent deletion must reuse normal cancellation without a separate stop or admission protocol.'
Assert ($worker -notmatch 'WaitForChatStopAsync' -and $agentService -notmatch 'WaitForChatStopAsync|ActiveMessage|CancelAfter|Task.Delay') 'Agent chat deletion reintroduced stop/join or active-message polling.'
Assert ($executorService -notmatch 'BlockChats|UnblockChats|HasActiveChatWork' -and $executorStore -notmatch 'public void BlockChats|public void UnblockChats|public bool HasActiveChatWork|EnsureChatAvailable|SELECT 1 FROM BlockedChats' -and $executorStore -match 'DROP TABLE IF EXISTS BlockedChats') 'Removed Executor chat-blocking protocol or legacy table migration was reintroduced.'
Assert ($store -match 'SqliteDatabase\.DropColumnIfExists\(connection, "Executions", "Requester"\)') "Legacy requester column is not cleaned up during schema migration."

Assert ($policyContext -match 'ExecutionEvidence' -and $evaluation -match 'executor\.List' -and $evaluation -match 'AgentExecutionKind\.Shell') "Policy evaluation does not combine immutable Agent and Executor evidence."
Assert ($evaluation -match 'Registry\.Get\(CommandBehavior\.Shell\)\.Name' -and $policyDecoder -match 'RequiredSuccessfulCommands' -and $policyDecoder -match 'AgentExecutionStatus\.Completed') "Successful Executor shell evidence cannot satisfy completion requirements."
Assert ($policyContext -match 'CommandDefinition Command' -and $policyContext -notmatch 'string Kind,\s*string Request') "Policy actions remain opaque string kind/request pairs."
Assert ($mapper -match 'AgentExecutionView' -and $program -match 'AgentApiMapper\.ToView') "Persistence records are still exposed directly through execution endpoints."

Assert ($agentService -match 'Policy does not allow environment variable' -and $agentService -match 'StartsWith\("MEZHS_"') "Caller environment variables are not policy-scoped/reserved."
Assert ($program -notmatch '/v1/metrics|AgentMetrics' -and $evaluation -notmatch 'AgentMetrics' -and $agentClient -notmatch 'GetMetricsAsync|AgentMetricsView') "Unused Agent metrics infrastructure still exists."
Assert ($program -notmatch 'X-MEZHS-Requester|GetRequester|Requester' -and $agentWebHost -notmatch 'X-MEZHS-Requester|Requester' -and $agentClient -notmatch 'X-MEZHS-Requester|Requester') "Unauthenticated requester provenance still exists at API boundaries."
Assert ($models -notmatch '\bRequester\b' -and $store -notmatch 'Requester TEXT|\$requester|record\.Requester|GetOrdinal\("Requester"\)' -and $shell -notmatch 'MEZHS_REQUESTER|\.Requester' -and $agentWebApp -notmatch '\brequester\b') "Requester residue remains in persistence, shell context, or dashboard."
Assert ($sharedChat -match 'MarkdownContent' -and $markdown -match 'RichDocumentView' -and $markdown -match 'prompt-text' -and $markdown -notmatch 'react-markdown|remark-gfm|remarkGfm|remarkRichMarkup|remarkMdx|extractRichQuestions|StaticMarkup|@mdx-js/mdx') "Shared chat rendering does not own safe canonical Markdown presentation."
Assert ($targetPicker -match 'ConnectionModelPicker' -and
        $targetPicker -match 'target-picker-field' -and
        $targetPicker -notmatch 'className="connection-picker"|className="model-picker"|connection-avatar' -and
        $sharedChat -match 'sideControls\?: ReactNode' -and
        $sharedChat -match 'composer-side-controls' -and
        $agentWebApp -match 'sideControls=\{\(' -and
        $agentWebApp -notmatch 'agent-target-picker-header|agent-target-picker-new') "Integration/model target selection is not symmetric and prompt-adjacent through shared UI."
Assert ($agentWebHost -match 'HttpCompletionOption\.ResponseHeadersRead' -and
        $agentWebHost -match 'CopyToAsync' -and
        $agentWebHost -match 'catch \(HttpRequestException\)' -and
        $agentWebHost -match 'Response\.HasStarted' -and
        $agentWebHost -match 'Timeout\.InfiniteTimeSpan') "Agent Web proxy does not own streamed upstream response failures for the full response lifetime."
Assert ($resize -match 'useLayoutEffect' -and $resize -notmatch 'useEffect') "Composer resize still occurs after paint."

Write-Host "PASS: Agent owns generic per-turn targets and reasoning/admission/cancel/recovery state, Executor owns shell lifecycle/evidence, shared UI owns connection/model selection, and the Agent Web proxy owns streamed transport failures."
