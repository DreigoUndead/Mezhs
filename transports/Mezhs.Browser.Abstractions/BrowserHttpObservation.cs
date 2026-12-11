namespace Mezhs.Browser;

public sealed record BrowserHttpObservation(
    long Sequence, string SessionId, string RequestId, int Hop,
    long? StartedAt = null, string? MessageId = null, string? Method = null,
    string? Route = null, string? Category = null, int? Status = null,
    string? MediaType = null, string? Outcome = null, long? DurationMs = null,
    bool? FromCache = null, string? Validation = null, string? ResponseShape = null,
    string? RequestSummary = null, string? ResponseSummary = null);

public sealed record BrowserHttpHistorySink(
    Func<Task> Begin, Action<BrowserHttpObservation> Observe, Func<long?, Task> End);
