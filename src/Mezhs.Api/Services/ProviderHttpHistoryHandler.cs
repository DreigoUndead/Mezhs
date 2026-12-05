using System.Diagnostics;
using Mezhs.Browser;

namespace Mezhs.Services;

internal sealed class ProviderHttpHistoryHandler(BrowserHttpHistorySink history, string? messageId)
    : DelegatingHandler(new SocketsHttpHandler { AllowAutoRedirect = false })
{
    private sealed record Dispatch(string Id, long Timestamp);
    private static readonly HttpRequestOptionsKey<Dispatch> DispatchKey = new("Mezhs.ProviderHttpHistory");
    private readonly object _gate = new();
    private long _sequence;
    private bool _began;
    private bool _closed;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_began)
            {
                _began = true;
                _ = history.Begin();
            }
        }
        var dispatch = new Dispatch(Guid.NewGuid().ToString("N"), Stopwatch.GetTimestamp());
        request.Options.Set(DispatchKey, dispatch);
        Observe(dispatch, (sequence, id) => new(sequence, "direct", id, 0,
            StartedAt: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), MessageId: messageId,
            Method: request.Method.Method, Route: SafeRoute(request.RequestUri), Category: "request"));
        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            Observe(dispatch, (sequence, id) => new(sequence, "direct", id, 0,
                Status: (int)response.StatusCode, MediaType: response.Content.Headers.ContentType?.MediaType));
            return response;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Complete(request, "cancelled");
            throw;
        }
        catch
        {
            Complete(request, "network_failure");
            throw;
        }
    }

    public void Complete(HttpRequestMessage request, string outcome)
    {
        if (request.Options.TryGetValue(DispatchKey, out var dispatch))
            Observe(dispatch, (sequence, id) => new(sequence, "direct", id, 0,
                Outcome: outcome, DurationMs: (long)Stopwatch.GetElapsedTime(dispatch.Timestamp).TotalMilliseconds));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        Task? completion = null;
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            if (_began) completion = history.End(_sequence);
        }
        // Keep the worker's final commit independent of an indefinitely locked database.
        if (completion is not null) _ = completion.Wait(TimeSpan.FromSeconds(2));
    }

    private void Observe(Dispatch dispatch, Func<long, string, BrowserHttpObservation> create)
    {
        lock (_gate)
        {
            if (!_closed)
            {
                var sequence = ++_sequence;
                Report(() => history.Observe(create(sequence, dispatch.Id)));
            }
        }
    }

    private static void Report(Action action)
    {
        try { action(); }
        catch (Exception ex) { Console.Error.WriteLine($"Provider request history write failed ({ex.GetType().Name})."); }
    }

    private static string SafeRoute(Uri? uri) => uri?.AbsolutePath switch
    {
        "/v1/responses" => "/v1/responses",
        "/v1/chat/completions" => "/v1/chat/completions",
        "/v1/models" => "/v1/models",
        "/v1/files" => "/v1/files",
        _ => "provider request"
    };
}
