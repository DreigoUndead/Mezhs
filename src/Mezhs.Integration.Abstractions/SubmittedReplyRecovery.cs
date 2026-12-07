namespace Mezhs.Integrations;

public interface ISubmittedReplyRecovery
{
    Task<PromptResult?> ReadSubmittedReplyAsync(
        string chatId, string conversationId, string requestId, string? model,
        CancellationToken cancellationToken);
}

public sealed class SubmittedReplyUnavailableException(string conversationId)
    : InvalidOperationException(SubmittedReplyUnavailableException.Description)
{
    public const string Description = "Provider did not return a completed reply for the submitted turn.";
    public string ConversationId { get; } = conversationId;
}
