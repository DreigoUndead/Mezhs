using System.Collections.Concurrent;
using System.Threading.Channels;
using Mezhs.Agent.Commands;
using Mezhs.Agent.Models;
using Mezhs.Agent.Persistence;
using Mezhs.Agent.Policy;
using Mezhs.Api.Contracts;
using Mezhs.Console.Executor;
using Mezhs.Services;

namespace Mezhs.Agent.Services;

public sealed class AgentWorker : BackgroundService
{
    private readonly AgentStore _store;
    private readonly PolicyRegistry _policies;
    private readonly ChatService _chats;
    private readonly ChatStore _chatStore;
    private readonly MessageService _messages;
    private readonly IntegrationRegistry _integrations;
    private readonly AgentPromptBuilder _prompts;
    private readonly PolicyEvaluationService _evaluations;
    private readonly CommandBatchAdapter _parser;
    private readonly Interpreter _commands;
    private readonly ExecutorService _executor;
    private readonly AgentRecoveryState _recovery;
    private readonly AgentAttachmentStaging _attachments;
    private readonly Channel<bool> _wake;
    private readonly Dictionary<string, Task> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _activeModelMessages =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cancellationSync = new();
    private readonly object _inFlightSync = new();
    private readonly ILogger<AgentWorker> _logger;
    private readonly Dictionary<string, CancellationTokenSource> _cancellations =
        new(StringComparer.OrdinalIgnoreCase);

    public AgentWorker(
        AgentStore store,
        PolicyRegistry policies,
        ChatService chats,
        ChatStore chatStore,
        MessageService messages,
        IntegrationRegistry integrations,
        AgentPromptBuilder prompts,
        PolicyEvaluationService evaluations,
        CommandBatchAdapter parser,
        Interpreter commands,
        ExecutorService executor,
        AgentRecoveryState recovery,
        AgentAttachmentStaging attachments,
        ILogger<AgentWorker> logger)
    {
        _store = store;
        _policies = policies;
        _chats = chats;
        _chatStore = chatStore;
        _messages = messages;
        _integrations = integrations;
        _prompts = prompts;
        _evaluations = evaluations;
        _parser = parser;
        _commands = commands;
        _executor = executor;
        _recovery = recovery;
        _attachments = attachments;
        _logger = logger;
        _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    public void SignalWork() => _wake.Writer.TryWrite(true);

    public bool TryGetActiveModelMessage(string executionId, out string messageId) =>
        _activeModelMessages.TryGetValue(executionId, out messageId!);

    public ExecutionRecord Cancel(string executionId)
    {
        var current = _store.GetExecution(executionId)
            ?? throw new ResourceNotFoundException($"Execution '{executionId}' was not found.");
        if (current.Kind != AgentExecutionKind.Agent || current.ParentExecutionId is not null)
            throw new RequestValidationException("Only root Agent executions can be cancelled directly.");

        var (record, changed) = _store.RequestCancel(executionId);
        if (changed)
            SignalWork();
        if (!changed || record.Status != AgentExecutionStatus.CancelRequested)
            return record;

        if (!string.IsNullOrWhiteSpace(record.ChatId))
        {
            foreach (var shell in _executor.List(record.ChatId)
                         .Where(shell => !shell.IsTerminal &&
                                         string.Equals(shell.ParentExecutionId, executionId, StringComparison.OrdinalIgnoreCase)))
            {
                _executor.Kill(shell.Id);
            }
        }

        lock (_cancellationSync)
        {
            if (_cancellations.TryGetValue(executionId, out var cancellation))
                cancellation.Cancel();
        }
        return record;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        SignalWork();
        try
        {
            await foreach (var _ in _wake.Reader.ReadAllAsync(stoppingToken))
            {
                // Only the dispatcher reads or removes in-flight tasks. SQLite owns runnable order.
                KeyValuePair<string, Task>[] completed;
                lock (_inFlightSync)
                    completed = _inFlight.Where(pair => pair.Value.IsCompleted).ToArray();
                foreach (var (id, task) in completed)
                {
                    await task;
                    lock (_inFlightSync)
                        _inFlight.Remove(id);
                }

                while (!stoppingToken.IsCancellationRequested)
                {
                    ExecutionRecord? execution;
                    lock (_inFlightSync)
                        execution = _store.TryClaimNextQueuedExecution(_inFlight.Keys);
                    if (execution is null)
                        break;

                    // Schedule independently; a long-running execution never occupies a dispatcher slot.
                    var task = Task.Run(() => RunExecutionAsync(execution, stoppingToken));
                    lock (_inFlightSync)
                        _inFlight.Add(execution.ExecutionId, task);
                    // Notify only once the task itself has completed, so it is always collectible.
                    task.GetAwaiter().OnCompleted(SignalWork);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            // Stop claiming before waiting. All started executions retain their cancellation lifetime.
            Task[] remaining;
            lock (_inFlightSync)
                remaining = _inFlight.Values.ToArray();
            await Task.WhenAll(remaining);
            lock (_inFlightSync)
                _inFlight.Clear();
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _wake.Writer.TryComplete();
        return base.StopAsync(cancellationToken);
    }

    private async Task RunExecutionAsync(ExecutionRecord execution, CancellationToken stoppingToken)
    {
        try
        {
            await ProcessAsync(execution, stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected failure in Agent execution {ExecutionId}", execution.ExecutionId);
            try
            {
                if (_store.GetExecution(execution.ExecutionId)?.Status == AgentExecutionStatus.CancelRequested)
                    _store.CompleteCancellation(execution.ExecutionId);
                else
                    _store.Fail(execution.ExecutionId, ex.Message);
            }
            catch (Exception persistenceError)
            {
                _logger.LogError(persistenceError, "Could not persist failure for {ExecutionId}", execution.ExecutionId);
            }
        }
    }

    private async Task ProcessAsync(ExecutionRecord execution, CancellationToken stoppingToken)
    {
        var executionId = execution.ExecutionId;
        var retryMessageId = execution.RetryMessageId;
        var submittedMessageId = retryMessageId;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var retainedConversation = false;
        lock (_cancellationSync)
            _cancellations[executionId] = cancellation;
        try
        {
            // Cancellation may have reached SQLite before the token was registered.
            if (_store.GetExecution(executionId)?.Status == AgentExecutionStatus.CancelRequested)
                cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
            var policy = _policies.Get(execution.PolicyId);
            var recovering = _recovery.TryTake(executionId);

            var chatId = execution.ChatId;
            AgentChatRecord? previouslyOwnedAgentChat;
            // A new core chat is not visible to deletion before its Agent claim.
            lock (_chatStore.DeletionSync)
            {
                previouslyOwnedAgentChat = chatId is null ? null : _store.GetAgentChat(chatId);
                if (string.IsNullOrWhiteSpace(chatId))
                {
                    chatId = _chats.Create(new CreateChatRequest(execution.ConnectionId)).ChatId;
                    cancellation.Token.ThrowIfCancellationRequested();
                }
                else
                {
                    chatId = _chatStore.GetChat(chatId)?.ChatId
                        ?? throw new ResourceNotFoundException($"Chat '{chatId}' was not found in MEŽS.");
                }

                _store.ClaimAgentChat(
                    executionId,
                    chatId,
                    execution.PolicyId,
                    execution.Source,
                    execution.SourceReference,
                    execution.Environment);
            }
            execution.ChatId = chatId;
            await _integrations.RetainConversationAsync(execution.ConnectionId, chatId);
            retainedConversation = true;
            _store.ValidateAgentChatRunnable(chatId);

            var existingMessages = _chats.GetMessages(chatId);
            var successorId = retryMessageId is { } retryTarget
                ? _chatStore.GetMessages(chatId).Where(message =>
                        message.ResumedFromMessageId == retryTarget && message.Role == "user" &&
                        message.ConnectionId == execution.ConnectionId && message.ReplayOfMessageId is null)
                    .Select(message => message.MessageId).SingleOrDefault()
                : null;
            var attachmentMessageId = successorId ?? retryMessageId;
            _attachments.Reconcile(executionId, attachmentMessageId is null
                ? existingMessages
                : existingMessages.Where(message => message.MessageId == attachmentMessageId).ToArray());
            var hasCompletedAgentHistory = existingMessages.Any(message =>
                message.Role == "user" && message.Status == MessageStatus.Completed);
            var includePolicyInstructions = previouslyOwnedAgentChat is null || !hasCompletedAgentHistory;
            AgentPrompt nextPrompt;

            RecoveredReply? recoveredReply = null;
            if (successorId is not null)
            {
                submittedMessageId = successorId;
                var reply = await _messages.WaitForReplyAsync(successorId, cancellation.Token);
                _store.ClearModelRetry(executionId, retryMessageId!);
                retryMessageId = null;
                recoveredReply = new RecoveredReply(reply.MessageId, reply.Content);
            }
            else if (retryMessageId is not null)
            {
                var reply = await _messages.RecoverSubmittedReplyAsync(chatId, retryMessageId, cancellation.Token);
                recoveredReply = new RecoveredReply(reply.MessageId, reply.Content);
            }
            else if (recovering)
            {
                recoveredReply = await RecoverReplyAsync(existingMessages, cancellation.Token);
            }

            if (recoveredReply is not null)
            {
                var recovered = await ProcessReplyAsync(
                    execution,
                    policy,
                    recoveredReply.MessageId,
                    recoveredReply.Content,
                    cancellation.Token);
                if (recovered.Completed)
                    return;
                nextPrompt = recovered.NextPrompt!;
            }
            else
            {
                nextPrompt = _prompts.BuildInitial(execution, policy, includePolicyInstructions);
            }

            while (true)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                _store.ValidateAgentChatRunnable(chatId);

                ApiMessage reply;
                try
                {
                    reply = await _messages.SendWithReplyAsync(
                        new PostMessageRequest(
                            Content: nextPrompt.Content,
                            ConnectionId: execution.ConnectionId,
                            ChatId: chatId,
                            Origin: nextPrompt.Origin,
                            Model: execution.Model,
                            FileIds: _attachments.Pending(executionId)),
                        cancellation.Token,
                        posted =>
                        {
                            submittedMessageId = posted.MessageId;
                            if (retryMessageId is not null)
                            {
                                _store.ClearModelRetry(executionId, retryMessageId);
                                retryMessageId = null;
                            }
                            _attachments.MarkSubmitted(executionId, posted);
                            _activeModelMessages[executionId] = posted.MessageId;
                        }, resumedFromMessageId: retryMessageId);
                }
                finally
                {
                    _activeModelMessages.TryRemove(executionId, out _);
                }

                var processed = await ProcessReplyAsync(
                    execution,
                    policy,
                    reply.MessageId,
                    reply.Content,
                    cancellation.Token);
                if (processed.Completed)
                    return;
                nextPrompt = processed.NextPrompt!;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Executor work remains detached. AgentRecoveryState requeues this root on the next boot.
        }
        catch (OperationCanceledException)
        {
            _store.CompleteCancellation(executionId);
        }
        catch (Exception ex)
        {
            if (_store.GetExecution(executionId)?.Status == AgentExecutionStatus.CancelRequested)
                _store.CompleteCancellation(executionId);
            else
            {
                var failedTurn = submittedMessageId is null ? null : _chatStore.GetMessage(submittedMessageId);
                _store.Fail(executionId, ex.Message, failedTurn is
                    { Status: MessageStatus.Failed, Origin: "command-result", RecoveryConversationId: not null }
                    ? failedTurn.MessageId : null);
            }
        }
        finally
        {
            _activeModelMessages.TryRemove(executionId, out _);
            // Model-send permits were released after each turn; retire the warm window here.
            if (retainedConversation && !string.IsNullOrWhiteSpace(execution.ChatId))
            {
                try { await _integrations.ReleaseConversationAsync(execution.ConnectionId, execution.ChatId); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not release browser context for {ChatId}", execution.ChatId); }
            }
            // Serialize disposal against concurrent Cancel(), including its synchronous callbacks.
            lock (_cancellationSync)
            {
                _cancellations.Remove(executionId);
                cancellation.Dispose();
            }
        }
    }

    private async Task<RecoveredReply?> RecoverReplyAsync(
        IReadOnlyList<ApiChatHistoryMessage> messages,
        CancellationToken cancellationToken)
    {
        var latest = messages
            .OrderBy(message => message.CreatedAt)
            .ThenBy(message => message.MessageId, StringComparer.Ordinal)
            .LastOrDefault();
        if (latest is null)
            return null;

        if (string.Equals(latest.Role, "assistant", StringComparison.OrdinalIgnoreCase))
        {
            if (latest.Status is MessageStatus.Failed or MessageStatus.Cancelled)
                throw new InvalidOperationException(latest.Error ?? $"Latest assistant message ended as {latest.Status}.");
            return new RecoveredReply(latest.MessageId, latest.Content);
        }

        if (!string.Equals(latest.Role, "user", StringComparison.OrdinalIgnoreCase))
            return null;

        var reply = await _messages.WaitForReplyAsync(latest.MessageId, cancellationToken);
        return new RecoveredReply(reply.MessageId, reply.Content);
    }

    private async Task<ReplyProcessing> ProcessReplyAsync(
        ExecutionRecord execution,
        PolicyContext policy,
        string replyMessageId,
        string replyContent,
        CancellationToken cancellationToken)
    {
        var interpretation = await _commands.InterpretAsync(
            execution,
            policy,
            replyMessageId,
            replyContent,
            cancellationToken);
        if (interpretation.Error is { } commandError)
        {
            if (interpretation.Results.Count == 0)
                return new ReplyProcessing(false, _prompts.BuildCommandCorrection(commandError, policy));
            var resultsPrompt = _prompts.BuildCommandResults(interpretation.Results, policy);
            return new ReplyProcessing(false, resultsPrompt with
            {
                Content = $"Command execution stopped: {commandError}\nPreviously executed command results follow; do not replay them.\n{resultsPrompt.Content}"
            });
        }

        if (interpretation.Results.Count > 0)
        {
            if (interpretation.CompletionClaimed &&
                _attachments.Pending(execution.ExecutionId).Count == 0 &&
                interpretation.Results.All(result => result.Succeeded))
            {
                var sameTurnCompletion = _evaluations.EvaluateCompletion(policy, execution, completionClaimed: true);
                if (sameTurnCompletion.State == PolicyCompletionState.Accepted)
                    return CompleteExecution(execution);
            }

            return new ReplyProcessing(false, _prompts.BuildCommandResults(interpretation.Results, policy));
        }

        var completion = _evaluations.EvaluateCompletion(
            policy,
            execution,
            interpretation.CompletionClaimed);
        if (completion.State == PolicyCompletionState.Accepted &&
            _attachments.Pending(execution.ExecutionId).Count == 0)
            return CompleteExecution(execution);

        return new ReplyProcessing(
            false,
            completion.State == PolicyCompletionState.Rejected
                ? _prompts.BuildPolicyCorrection(completion.Error ?? throw new InvalidOperationException("Rejected completion requires an error."), policy)
                : _prompts.BuildContinue(policy));
    }

    private ReplyProcessing CompleteExecution(ExecutionRecord execution)
    {
        if (_store.Complete(execution.ExecutionId, BuildExecutionResult(execution)))
            return new ReplyProcessing(true, null);
        if (_store.GetExecution(execution.ExecutionId)?.Status == AgentExecutionStatus.CancelRequested)
        {
            _store.CompleteCancellation(execution.ExecutionId);
            return new ReplyProcessing(true, null);
        }
        throw new InvalidOperationException("Agent execution changed state before completion could be recorded.");
    }

    private string? BuildExecutionResult(ExecutionRecord execution)
    {
        if (string.IsNullOrWhiteSpace(execution.ChatId))
            return null;

        var visible = new List<string>();
        foreach (var message in GetExecutionMessages(_chats.GetMessages(execution.ChatId), execution.ExecutionId))
        {
            if (!string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ||
                message.Status != MessageStatus.Completed)
            {
                continue;
            }

            try
            {
                var content = _parser.Parse(message.Content).VisibleContent;
                if (!string.IsNullOrWhiteSpace(content))
                    visible.Add(content.Trim());
            }
            catch (CommandParseException)
            {
                // Malformed protocol turns were rejected by runtime validation and are not execution results.
            }
        }

        return visible.Count == 0 ? null : string.Join("\n\n", visible);
    }

    private static IEnumerable<ApiChatHistoryMessage> GetExecutionMessages(
        IReadOnlyList<ApiChatHistoryMessage> messages,
        string executionId)
    {
        var envelope = $"[MEŽS AGENT EXECUTION {executionId}]";
        var inExecution = false;
        foreach (var message in messages
                     .OrderBy(message => message.CreatedAt)
                     .ThenBy(message => message.MessageId, StringComparer.Ordinal))
        {
            if (string.Equals(message.Role, "user", StringComparison.OrdinalIgnoreCase) &&
                message.Content.StartsWith("[MEŽS AGENT EXECUTION ", StringComparison.Ordinal))
            {
                inExecution = message.Content.StartsWith(envelope, StringComparison.Ordinal);
                continue;
            }

            if (inExecution)
                yield return message;
        }
    }

    private sealed record RecoveredReply(string MessageId, string Content);
    private sealed record ReplyProcessing(bool Completed, AgentPrompt? NextPrompt);
}
