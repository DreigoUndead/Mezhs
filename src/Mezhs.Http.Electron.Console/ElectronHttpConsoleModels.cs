using Mezhs.Console;

namespace Mezhs.Http.Electron.Console;

public sealed class SessionView : ReturnObjectBase
{
    public string Id { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsVisible { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public int InactivityTimeoutSeconds { get; set; }

    internal static SessionView From(SessionInfo info) => new()
    {
        Id = info.Id.ToString("D"),
        Url = info.Url ?? "",
        Title = info.Title ?? "",
        IsVisible = info.IsVisible,
        CreatedAt = info.CreatedAt,
        LastActivityAt = info.LastActivityAt,
        InactivityTimeoutSeconds = (int)Math.Round(info.InactivityTimeout.TotalSeconds)
    };
}

public sealed class CookieView : ReturnObjectBase
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = "[REDACTED]";
    public string Domain { get; set; } = string.Empty;
    public bool HostOnly { get; set; }
    public string Path { get; set; } = "/";
    public bool Secure { get; set; }
    public bool HttpOnly { get; set; }
    public bool Session { get; set; }
    public string SameSite { get; set; } = "unspecified";

    internal static CookieView From(BrowserCookie cookie, bool includeValue) => new()
    {
        Name = cookie.Name,
        Value = includeValue ? cookie.Value : "[REDACTED]",
        Domain = cookie.Domain ?? "",
        HostOnly = cookie.HostOnly ?? false,
        Path = cookie.Path ?? "/",
        Secure = cookie.Secure,
        HttpOnly = cookie.HttpOnly,
        Session = cookie.Session,
        SameSite = cookie.SameSite ?? "unspecified"
    };
}

public sealed class HttpCallView : ReturnObjectBase
{
    public int StatusCode { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public long BodyBytes { get; set; }
    public string BodyPreview { get; set; } = string.Empty;
}
