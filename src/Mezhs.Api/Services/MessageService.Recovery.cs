using Mezhs.Api.Contracts;
using Mezhs.Integrations;
using Mezhs.Models;

namespace Mezhs.Services;

public sealed partial class MessageService
{
    public async Task<ApiMessage> RecoverSubmittedReplyAsync(
        string chatId, string messageId, CancellationToken cancellationToken)
    {
        var gate = _chatGates.GetOrAdd(chatId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            StoredMessage request;
            lock (store.DeletionSync)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = GetRecoveryTarget(chatId, messageId);
                request = target.Request;
                if (target.Reply is { } storedReply)
                {
                    if (request.Status != MessageStatus.Completed)
                    {
                        var result = new PromptResult(storedReply.Content, storedReply.MessageId,
                            storedReply.Model ?? "default", request.RecoveryConversationId,
                            RemoteParentMessageId: storedReply.MessageId);
                        SaveCompletedTurn(request, storedReply, result, continued: true, adopt: true);
                    }
                    return ToApi(storedReply);
                }
            }

            if (integrations.Get(request.ConnectionId) is not ISubmittedReplyRecovery reader)
                throw new InvalidOperationException("The selected connection cannot recover a submitted reply.");
            var recovered = await reader.ReadSubmittedReplyAsync(chatId, request.RecoveryConversationId!,
                messageId, request.Model, cancellationToken)
                ?? throw new InvalidOperationException("ChatGPT still has no completed reply for this turn.");
            if (recovered.ProviderId != request.RecoveryConversationId)
                throw new InvalidOperationException("The recovered reply belongs to a different provider conversation.");

            var reply = await CreateReplyAsync(request, recovered);
            lock (store.DeletionSync)
            {
                cancellationToken.ThrowIfCancellationRequested();
                GetRecoveryTarget(chatId, messageId);
                SaveCompletedTurn(request, reply, recovered, continued: true);
            }
            return ToApi(reply);
        }
        finally
        {
            gate.Release();
        }
    }

    private (StoredMessage Request, StoredMessage? Reply) GetRecoveryTarget(string chatId, string messageId)
    {
        var request = store.GetMessage(messageId);
        if (request is null || request.ChatId != chatId || request.Role != "user" ||
            request.Origin != "command-result" || request.ReplayOfMessageId is not null ||
            request.Status is not (MessageStatus.Failed or MessageStatus.Completed) ||
            string.IsNullOrWhiteSpace(request.RecoveryConversationId))
            throw new RequestValidationException("This message has no eligible submitted turn to recover.");

        var later = store.GetMessages(chatId).Where(message => ComesBefore(request, message)).ToArray();
        var reply = later.Length == 1 ? later[0] : null;
        if (reply is not null && reply.Role == "assistant" && reply.Status == MessageStatus.Completed &&
            reply.ConnectionId == request.ConnectionId && reply.ParentMessageId == messageId &&
            (request.ReplyMessageId is null || request.ReplyMessageId == reply.MessageId))
            return (request, reply);
        if (later.Length == 0 && request.Status == MessageStatus.Failed && request.ReplyMessageId is null)
            return (request, null);
        throw new RequestValidationException("This message is no longer the latest model turn.");
    }

    private async Task<StoredMessage> CreateReplyAsync(StoredMessage request, PromptResult result)
    {
        var fileIds = new List<string>();
        foreach (var output in result.Files ?? [])
        {
            try
            {
                var imported = await files.ImportAsync(request.ConnectionId, output.Path,
                    output.Name, output.ContentType, FileSource.Assistant);
                fileIds.Add(imported.FileId);
            }
            finally
            {
                if (output.DeleteAfterImport)
                {
                    try { File.Delete(output.Path); }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"Could not remove integration output '{output.Path}': {ex.Message}");
                    }
                }
            }
        }

        return new StoredMessage
        {
            MessageId = result.MessageId,
            ChatId = request.ChatId,
            ConnectionId = request.ConnectionId,
            Role = "assistant",
            Origin = "assistant",
            Content = result.Text,
            Data = result.Data?.Clone(),
            Model = result.Model,
            FileIds = fileIds,
            ParentMessageId = request.MessageId,
            Status = MessageStatus.Completed,
            StartedAt = request.StartedAt,
            CompletedAt = DateTimeOffset.UtcNow
        };
    }

    private void SaveCompletedTurn(
        StoredMessage request, StoredMessage reply, PromptResult result, bool continued, bool adopt = false)
    {
        var chat = store.GetChat(request.ChatId)
            ?? throw new ResourceNotFoundException($"Chat '{request.ChatId}' was not found.");
        if (!adopt)
        {
            if (string.IsNullOrWhiteSpace(reply.MessageId) || store.GetMessage(reply.MessageId) is not null)
                throw new InvalidOperationException("Integration returned a missing or duplicate assistant message id.");
            store.SaveMessage(reply);
        }

        var state = chat.RemoteStates.FirstOrDefault(candidate =>
            string.Equals(candidate.ConnectionId, request.ConnectionId, StringComparison.OrdinalIgnoreCase));
        UpdateRemoteState(chat, request.ConnectionId, state, continued, result, reply.MessageId);
        store.SaveChat(chat);
        request.ReplyMessageId = reply.MessageId;
        request.Status = MessageStatus.Completed;
        request.Error = null;
        request.CompletedAt = reply.CompletedAt;
        store.SaveMessage(request);
    }
}
