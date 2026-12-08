using System.Net;
using Mezhs.Browser;

namespace Mezhs.Integrations.Browser;

/// <summary>
/// Binds typed HTTP operations to an existing Electron browser operation/context.
/// It never creates a new browser host, login session or HTTP credential store.
/// </summary>
public sealed class BrowserHttpExecutor(IChatBrowserTransport transport)
{
    private readonly IntegrationHttpClient _http = new(
        async (request, report, token) =>
            await (request.RetirementToken.CanBeCanceled
                ? transport.InvokeRetirableAsync<HttpTransportResponse>(
                    "typedHttp", request, null,
                    progress => report?.Invoke(new HttpTransferProgress(progress.State, progress.Detail)),
                    request.RetirementToken, token)
                : transport.InvokeWithProgressAsync<HttpTransportResponse>(
                    "typedHttp", request,
                    progress => report?.Invoke(new HttpTransferProgress(progress.State, progress.Detail)),
                    token)),
        async (request, onEvent, report, token) =>
        {
            void Event(System.Text.Json.JsonElement value)
            {
                if (value.ValueKind != System.Text.Json.JsonValueKind.String)
                    throw new InvalidOperationException("Browser stream event was not a string.");
                onEvent(value.GetString() ?? "");
            }
            void Progress(BrowserOperationProgress progress) =>
                report?.Invoke(new HttpTransferProgress(progress.State, progress.Detail));
            return await (request.RetirementToken.CanBeCanceled
                ? transport.InvokeRetirableAsync<HttpTransportResponse>(
                    "typedHttp", request, Event, Progress, request.RetirementToken, token)
                : transport.InvokeWithEventsAsync<HttpTransportResponse>(
                    "typedHttp", request, Event, Progress, token));
        });

    public bool SupportsOperationRetirement => transport.SupportsOperationRetirement;

    public Task<BrowserBinaryTransferResult> TransferAsync(
        BrowserBinaryTransferRequest request,
        Action<BrowserOperationProgress>? reportProgress = null,
        CancellationToken cancellationToken = default) =>
        transport.InvokeWithProgressAsync<BrowserBinaryTransferResult>(
            "binaryTransfer", request, reportProgress, cancellationToken);

    public async Task<TResult> PollAsync<TRequest, TResponse, TResult>(
        HttpEndpoint<TRequest, TResponse> endpoint, TRequest? request,
        Func<TResponse, (TResult? Result, bool Active, string? ProgressKey)> observe,
        int intervalMs, int inactivityTimeoutMs, string timeoutMessage,
        CancellationToken cancellationToken) where TResult : class
    {
        var inactiveWait = 0;
        string? lastProgressKey = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = observe(await CallAsync(endpoint, request,
                cancellationToken: cancellationToken));
            if (observation.Result is not null) return observation.Result;
            var progressed = observation.ProgressKey is not null && observation.ProgressKey != lastProgressKey;
            if (progressed) lastProgressKey = observation.ProgressKey;
            if (observation.Active || progressed) inactiveWait = 0;
            else if (inactiveWait >= inactivityTimeoutMs)
                throw new InvalidOperationException(timeoutMessage);
            await Task.Delay(intervalMs, cancellationToken);
            if (!observation.Active) inactiveWait += intervalMs;
        }
    }

    public async Task<HttpTransportResponse> CallStreamAsync<TRequest, TResponse>(
        HttpEndpoint<TRequest, TResponse> endpoint,
        TRequest? request,
        Action<string> onEvent,
        string? turnMessageId = null,
        Action<BrowserOperationProgress>? reportProgress = null,
        CancellationToken cancellationToken = default,
        CancellationToken retirementToken = default)
    {
        try
        {
            return await _http.CallStreamAsync(endpoint, request, onEvent,
                turnMessageId,
                progress => reportProgress?.Invoke(new BrowserOperationProgress(
                    progress.State, progress.Detail)), cancellationToken, retirementToken);
        }
        catch (IntegrationHttpException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new BrowserAuthorizationRequiredException("Browser session authorization has expired.");
        }
    }

    public async Task<TResponse> CallAsync<TRequest, TResponse>(
        HttpEndpoint<TRequest, TResponse> endpoint,
        TRequest? request,
        Action<BrowserOperationProgress>? reportProgress = null,
        CancellationToken cancellationToken = default,
        CancellationToken retirementToken = default)
    {
        try
        {
            return await _http.CallAsync(endpoint, request,
                progress => reportProgress?.Invoke(new BrowserOperationProgress(
                    progress.State, progress.Detail)), cancellationToken, retirementToken);
        }
        catch (IntegrationHttpException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new BrowserAuthorizationRequiredException("Browser session authorization has expired.");
        }
    }
}

public sealed record BrowserBinaryTransferRequest(
    string Action, string Url, string? LocalPath = null, string? Name = null,
    string? ContentType = null, IReadOnlyDictionary<string, string>? Headers = null);

public sealed record BrowserBinaryTransferResult(
    long Size, int StatusCode, string? LocalPath = null, string? ContentType = null);
