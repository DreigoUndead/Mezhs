using Mezhs.Api.Contracts;
using Mezhs.Api.RichUi;
using Mezhs.Integrations;
using Mezhs.Models;

namespace Mezhs.Services;

public sealed class ChatService(
    ChatStore store,
    IntegrationRegistry integrations,
    RichTagCatalog tags)
{
    public IReadOnlyList<ApiChat> GetChats(string? connectionId = null) =>
        store.GetChats(connectionId)
            .Select(chat => ToApi(chat, store.GetMessages(chat.ChatId)))
            .ToArray();

    public ApiChat Create(CreateChatRequest request)
    {
        integrations.Get(request.ConnectionId);
        var chat = store.CreateChat(request.CategoryId);
        return ToApi(chat, [], request.ConnectionId);
    }

    public bool Exists(string chatId) => store.GetChat(chatId) is not null;

    public ApiChat? TryGet(string chatId)
    {
        var chat = store.GetChat(chatId);
        return chat is null ? null : ToApi(chat, store.GetMessages(chat.ChatId));
    }

    public ApiChat Get(string chatId) =>
        TryGet(chatId)
        ?? throw new ResourceNotFoundException($"Chat '{chatId}' was not found.");

    public IReadOnlyList<ApiChatHistoryMessage> GetMessages(string chatId)
    {
        if (store.GetChat(chatId) is null)
            throw new ResourceNotFoundException($"Chat '{chatId}' was not found.");
        return store.GetMessages(chatId).Select(message => MessageProjection.To<ApiChatHistoryMessage>(message, tags)).ToArray();
    }

    private static ApiChat ToApi(
        ChatRecord chat,
        IReadOnlyList<StoredMessage> messages,
        string? connectionId = null)
    {
        var resolvedConnectionId = connectionId
            ?? messages.LastOrDefault()?.ConnectionId
            ?? string.Empty;
        var title = chat.Title ??
            ChatStore.GetTitleFromPrompt(messages.FirstOrDefault(message => message.Role == "user")?.Content) ??
            "New chat";
        return new ApiChat(
            chat.ChatId,
            resolvedConnectionId,
            chat.CategoryId,
            chat.CreatedAt,
            chat.UpdatedAt,
            title);
    }
}
