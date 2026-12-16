using System.Net;
using System.Text.Json.Serialization;

namespace Mezhs.Http.Electron;

public sealed record SessionInfo(
    Guid Id,
    string? Url,
    string? Title,
    bool IsVisible,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivityAt,
    TimeSpan InactivityTimeout);

internal sealed record SessionInfoWire(
    Guid Id,
    string? Url,
    string? Title,
    bool IsVisible,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivityAt,
    double InactivityTimeoutSeconds)
{
    public SessionInfo ToPublic() => new(
        Id,
        Url,
        Title,
        IsVisible,
        CreatedAt,
        LastActivityAt,
        TimeSpan.FromSeconds(InactivityTimeoutSeconds));
}

public sealed record WindowRequest(
    int? Width = null,
    int? Height = null,
    int? X = null,
    int? Y = null);

public sealed record BrowserCookie(
    string Name,
    string Value,
    string? Domain = null,
    bool? HostOnly = null,
    string? Path = "/",
    bool Secure = false,
    bool HttpOnly = false,
    bool Session = false,
    double? ExpirationDate = null,
    string? SameSite = null,
    string? Url = null);

public sealed record CookieFilter(
    string? Url = null,
    string? Name = null,
    string? Domain = null);

public sealed record InputEvent(
    string Type,
    Dictionary<string, object?>? Data = null);

public sealed record RemoteHttpRequest(
    string Url,
    string Method,
    Dictionary<string, string[]>? Headers = null,
    Guid? ContextId = null,
    Guid? CorrelationId = null);

public sealed record RemoteHttpResponse(
    int StatusCode,
    Dictionary<string, string[]> Headers);

public sealed class ElectronServiceException(HttpStatusCode statusCode, string code, string message)
    : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

internal sealed record ServiceDiscoveryRecord(
    [property: JsonPropertyName("pid")] int Pid,
    [property: JsonPropertyName("baseUrl")] string BaseUrl,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("configPath")] string? ConfigPath,
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt);
