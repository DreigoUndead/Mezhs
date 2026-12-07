using System.Text.Json;

namespace Mezhs.Integrations.Browser;

// Connection-scoped definitions; each invocation creates its own turn bindings.
public abstract class BrowserEndpoints
{
    public abstract HttpEndpoint<object, ModelCatalog> Models { get; }
    public virtual bool CacheModels => false;
    public virtual bool AllowFiles => false;
    public virtual bool CanContinue(ChatContext chat) => !string.IsNullOrWhiteSpace(chat.ProviderId);
    public virtual HttpEndpoint<object, ModelCatalog> BindModels(string? accountMarker) => Models;
    public abstract Task<BrowserTurnEndpoints> CreateTurnAsync(
        BrowserHttpExecutor http, IntegrationConnection connection, ChatContext chat,
        PromptRequest request, bool isNew, string? accountMarker, CancellationToken cancellationToken);
}

public sealed record ModelCatalog(IReadOnlyList<IntegrationModel> Models, object? Diagnostic = null);
public sealed record BrowserCall<T>(HttpEndpoint<object, T> Definition, object? Request = null);

public abstract class BrowserTurnEndpoints
{
    public virtual BrowserCall<JsonElement>? Preference => null;
    public virtual string? PreferenceKey => null;
    public virtual bool IsUnavailable(IntegrationHttpException error) => false;
    public virtual Task UploadAsync(BrowserHttpExecutor http, CancellationToken token) => Task.CompletedTask;
    public virtual BrowserCall<JsonElement>? Initialize => null;
    public abstract BrowserCall<PromptResult> Send { get; }
    public virtual void ObserveEvent(string data) { }
    public virtual PromptResult? CompleteStream() => null;
    public virtual bool PollConversation => true;
    public virtual HttpEndpoint<object, JsonElement>? Conversation => null;
    public virtual bool RecoverOpenStream => false;
    public virtual long StreamProgressVersion => 0;

    public virtual (PromptResult? Result, bool Active, string? ProgressKey) ObserveConversation(JsonElement value) =>
        throw new NotSupportedException("No conversation response mapping was defined.");

    // The existing observation endpoint has a read-only mode for open streams.
    // Selection is deferred until the caller owns the completion decision.
    public virtual (Func<PromptResult>? Select, bool Active, string? ProgressKey) ObserveConversation(
        JsonElement value, bool openStream) =>
        throw new NotSupportedException("Open-stream observation is not supported.");
    public virtual int PollIntervalMs => 2000;
    public virtual int InactivityTimeoutMs => 20000;
    public virtual string TimeoutMessage => "No active generation detected.";
    public virtual Task<PromptResult> DownloadAsync(BrowserHttpExecutor http, PromptResult result,
        CancellationToken token) => Task.FromResult(result);
}
