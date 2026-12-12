using Mezhs.Agent.Models;
using Mezhs.Agent.Persistence;
using Mezhs.Api.Contracts;
using Mezhs.Console.Executor;
using Mezhs.Integrations;
using Mezhs.Models;
using Mezhs.Services;

namespace Mezhs.Agent.Services;

public sealed class AgentModelRetry(
    AgentStore store,
    AgentWorker worker,
    IntegrationRegistry integrations,
    ChatStore chats,
    ExecutorService executor)
{
    public AgentModelRetryView? GetModelRetry(string chatId, IReadOnlyList<AgentExecutionState> executions)
    {
        lock (chats.DeletionSync)
        {
            var pending = executions.FirstOrDefault(execution =>
                !execution.Status.IsTerminal() && execution.RetryMessageId is not null);
            if (pending is not null)
                return new AgentModelRetryView(pending.ExecutionId, pending.RetryMessageId!, Pending: true);

            var target = FindModelRetry(chatId, executions);
            if (target is null)
                return null;
            var error = target.Execution.Error == target.Message.Error ? null : target.Execution.Error;
            return new AgentModelRetryView(target.Execution.ExecutionId, target.Message.MessageId, Error: error);
        }
    }

    public ExecutionRecord RetryModelTurn(string executionId, string messageId)
    {
        ExecutionRecord queued;
        lock (chats.DeletionSync)
        {
            var execution = store.GetExecution(executionId);
            if (execution is null || execution.Kind != AgentExecutionKind.Agent || execution.ParentExecutionId is not null)
                throw new ResourceNotFoundException($"Agent execution '{executionId}' was not found.");
            var target = execution.ChatId is null ? null : FindModelRetry(execution.ChatId);
            if (target is null || target.Execution.ExecutionId != executionId || target.Message.MessageId != messageId)
                throw new RequestValidationException("This message is no longer available for Agent retry.");

            if (target.Message.RecoveryConversationId is null)
            {
                target.Message.RecoveryConversationId = target.ConversationId;
                chats.SaveMessage(target.Message);
            }
            queued = store.TryQueueModelRetry(executionId, messageId)
                ?? throw new RequestValidationException("This message is no longer available for Agent retry.");
        }
        worker.SignalWork();
        return queued;
    }

    private ModelRetryTarget? FindModelRetry(string chatId, IReadOnlyList<AgentExecutionState>? executions = null)
    {
        if (store.GetAgentChat(chatId) is not { Paused: false })
            return null;

        executions ??= store.GetExecutionStates(chatId);
        if (executions.FirstOrDefault() is not { Status: AgentExecutionStatus.Failed } latestExecution ||
            executions.Any(execution => !execution.Status.IsTerminal()))
            return null;
        var root = store.GetExecution(latestExecution.ExecutionId);
        if (root is not { Status: AgentExecutionStatus.Failed, ParentExecutionId: null } ||
            !integrations.TryGet(root.ConnectionId, out var integration) || integration is not ISubmittedReplyRecovery)
            return null;

        var history = chats.GetMessages(chatId);
        var latest = history.LastOrDefault();
        var message = root.RetryMessageId is { } retryMessageId ? chats.GetMessage(retryMessageId) : latest;
        if (message is not { Status: MessageStatus.Failed, Role: "user", Origin: "command-result",
                ReplayOfMessageId: null } || message.ChatId != chatId || message.ConnectionId != root.ConnectionId)
            return null;

        if (root.RetryMessageId == message.MessageId && message.RecoveryConversationId is { } conversationId)
        {
            var latestIsLinkedReply = history.Count > 1 && history[^2].MessageId == message.MessageId &&
                latest is { Role: "assistant", Status: MessageStatus.Completed } &&
                latest.ParentMessageId == message.MessageId && latest.ConnectionId == message.ConnectionId;
            return latest == message || latestIsLinkedReply ? new(root, message, conversationId) : null;
        }

        return latest == message ? FindLegacyModelRetry(root, message, history) : null;
    }

    private ModelRetryTarget? FindLegacyModelRetry(
        ExecutionRecord root, StoredMessage message, IReadOnlyList<StoredMessage> history)
    {
        if (root.StartedAt is not { } started || root.CompletedAt is not { } completed ||
            message.CreatedAt < started || message.CreatedAt > completed ||
            message.ActivityHistory.Any(activity => activity.State == "warning") ||
            message.Error is not { } error || root.Error != error ||
            !error.StartsWith($"System.InvalidOperationException: {SubmittedReplyUnavailableException.Description}",
                StringComparison.Ordinal) ||
            history.Count(candidate => candidate.CreatedAt >= started && candidate.CreatedAt <= completed &&
                candidate.Status == MessageStatus.Failed && candidate.Origin == "command-result" && candidate.Error == error) != 1)
            return null;

        var envelope = history.LastOrDefault(candidate => candidate.Role == "user" &&
            candidate.Content.StartsWith("[MEŽS AGENT EXECUTION ", StringComparison.Ordinal));
        if (envelope is null || !envelope.Content.StartsWith($"[MEŽS AGENT EXECUTION {root.ExecutionId}]",
                StringComparison.Ordinal) || history.Count < 3)
            return null;

        var predecessor = history[^2];
        if (predecessor.Role != "assistant" || predecessor.Status != MessageStatus.Completed ||
            predecessor.ConnectionId != message.ConnectionId || predecessor.CreatedAt < envelope.CreatedAt)
            return null;
        var state = chats.GetChat(message.ChatId)?.RemoteStates.FirstOrDefault(candidate =>
            candidate.ConnectionId == message.ConnectionId && candidate.LastLocalMessageId == predecessor.MessageId &&
            candidate.RemoteParentMessageId == predecessor.MessageId);
        if (state?.RemoteConversationId is not { Length: > 0 } conversationId)
            return null;

        var shell = executor.HasTerminalAgentCommand(message.ChatId, root.ExecutionId, predecessor.MessageId);
        var attachment = store.GetStagedAttachments(root.ExecutionId).Any(item =>
            item.TriggerMessageId == predecessor.MessageId && item.FileIds.All(message.FileIds.Contains) &&
            (item.ConsumedByMessageId is null || item.ConsumedByMessageId == message.MessageId));
        return shell || attachment ? new(root, message, conversationId) : null;
    }

    private sealed record ModelRetryTarget(ExecutionRecord Execution, StoredMessage Message, string ConversationId);
}
