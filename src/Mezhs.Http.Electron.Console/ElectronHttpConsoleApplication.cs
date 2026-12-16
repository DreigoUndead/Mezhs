using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Mezhs.Console;
using Mezhs.Http.Direct;

namespace Mezhs.Http.Electron.Console;

public sealed class ElectronHttpConsoleApplication : ConsoleApplication, IDisposable
{
    private readonly ElectronHttpClient _client;

    public ElectronHttpConsoleApplication()
        : this(new ElectronHttpClient(HttpConfigLoader.Load()))
    {
    }

    public ElectronHttpConsoleApplication(ElectronHttpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    [Command(Description = "Create a new isolated Electron browser session without closing it on CLI exit.", Example = "SessionCreate 1800")]
    public SessionView SessionCreate(int? timeoutSeconds = null)
    {
        TimeSpan? timeout = timeoutSeconds is { } sec
            ? (sec > 0 ? TimeSpan.FromSeconds(sec) : throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), "Timeout must be positive."))
            : null;
        var info = _client.CreateSessionAsync(timeout).GetAwaiter().GetResult();
        return SessionView.From(info);
    }

    [Command(Description = "List active Electron browser sessions without renewing inactivity timers.")]
    public IReadOnlyList<SessionView> SessionList()
    {
        var sessions = _client.ListSessionsAsync().GetAwaiter().GetResult();
        return sessions.Select(SessionView.From).ToArray();
    }

    [Command(Description = "Get status and current URL/title for one session without renewing inactivity.", Example = "SessionInfo 019b2b50-1000-7000-8000-000000000001")]
    public SessionView SessionInfo(Guid id)
    {
        var info = _client.GetSessionAsync(id).GetAwaiter().GetResult();
        return SessionView.From(info);
    }

    [Command(Description = "Explicitly close a session. When the last session closes, Electron exits.", Example = "SessionClose 019b2b50-1000-7000-8000-000000000001")]
    public string SessionClose(Guid id)
    {
        _client.CloseSessionAsync(id).GetAwaiter().GetResult();
        return $"Closed session {id:D}.";
    }

    [Command(Description = "Navigate a session page to a URL.", Example = "Navigate 019b2b50-1000-7000-8000-000000000001 https://example.com")]
    public SessionView Navigate(Guid id, string url)
    {
        var info = _client.NavigateAsync(id, url).GetAwaiter().GetResult();
        return SessionView.From(info);
    }

    [Command(Description = "Navigate back in session history if available.")]
    public SessionView Back(Guid id) =>
        SessionView.From(_client.BackAsync(id).GetAwaiter().GetResult());

    [Command(Description = "Navigate forward in session history if available.")]
    public SessionView Forward(Guid id) =>
        SessionView.From(_client.ForwardAsync(id).GetAwaiter().GetResult());

    [Command(Description = "Reload the current page in a session.")]
    public SessionView Reload(Guid id) =>
        SessionView.From(_client.ReloadAsync(id).GetAwaiter().GetResult());

    [Command(Description = "Stop current page navigation/loading.")]
    public SessionView Stop(Guid id) =>
        SessionView.From(_client.StopNavigationAsync(id).GetAwaiter().GetResult());

    [Command(Description = "Execute JavaScript in the session page context and print JSON result.", Example = "Execute 019b2b50-1000-7000-8000-000000000001 \"document.title\"")]
    public string Execute(Guid id, string script)
    {
        var result = _client.ExecuteJavaScriptAsync(id, script).GetAwaiter().GetResult();
        return result is null ? "null" : result.Value.GetRawText();
    }

    [Command(Description = "Capture a PNG screenshot of the session page to a local file.", Example = "Screenshot 019b2b50-1000-7000-8000-000000000001 example.png")]
    public string Screenshot(Guid id, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var bytes = _client.ScreenshotAsync(id).GetAwaiter().GetResult();
        var fullPath = Path.GetFullPath(outputPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(fullPath, bytes);
        return $"Saved {bytes.Length} bytes to {fullPath}.";
    }

    [Command(Description = "Make the session browser window visible.")]
    public SessionView Show(Guid id) =>
        SessionView.From(_client.ShowAsync(id).GetAwaiter().GetResult());

    [Command(Description = "Hide the session browser window without closing the session.")]
    public SessionView Hide(Guid id) =>
        SessionView.From(_client.HideAsync(id).GetAwaiter().GetResult());

    [Command(Description = "Resize or move the session browser window.")]
    public SessionView Window(Guid id, int? width = null, int? height = null, int? x = null, int? y = null) =>
        SessionView.From(_client.SetWindowAsync(id, new WindowRequest(width, height, x, y)).GetAwaiter().GetResult());

    [Command(Description = "Send a native input event (mouseDown, mouseUp, mouseMove, mouseWheel, keyDown, keyUp, char, insertText).", Example = "Input 019b2b50-1000-7000-8000-000000000001 mouseDown {x:120 y:240 button:\"left\" clickCount:1}")]
    public string Input(Guid id, string type, IReadOnlyDictionary<string, object?>? data = null)
    {
        Dictionary<string, object?>? mutable = data is null
            ? null
            : data.ToDictionary(k => k.Key, v => v.Value);
        _client.SendInputAsync(id, new InputEvent(type, mutable)).GetAwaiter().GetResult();
        return $"Dispatched {type}.";
    }

    [Command(Description = "List cookies in a session. Values are redacted unless includeValues is true.")]
    public IReadOnlyList<CookieView> CookiesGet(
        Guid id,
        string? url = null,
        string? name = null,
        string? domain = null,
        bool includeValues = false)
    {
        var cookies = _client.GetCookiesAsync(id, new CookieFilter(url, name, domain)).GetAwaiter().GetResult();
        return cookies.Select(c => CookieView.From(c, includeValues)).ToArray();
    }

    [Command(Description = "Set one cookie in a session.")]
    public string CookiesSet(
        Guid id,
        string url,
        string name,
        string value,
        string? domain = null,
        string path = "/",
        bool secure = false,
        bool httpOnly = false,
        string sameSite = "unspecified")
    {
        var cookie = new BrowserCookie(
            Name: name,
            Value: value,
            Domain: domain,
            HostOnly: string.IsNullOrWhiteSpace(domain),
            Path: path,
            Secure: secure,
            HttpOnly: httpOnly,
            SameSite: sameSite,
            Url: url);
        _client.SetCookiesAsync(id, [cookie]).GetAwaiter().GetResult();
        return $"Set cookie '{name}'.";
    }

    [Command(Description = "Remove one cookie by URL and name.")]
    public string CookiesRemove(Guid id, string url, string name)
    {
        _client.RemoveCookieAsync(id, url, name).GetAwaiter().GetResult();
        return $"Removed cookie '{name}'.";
    }

    [Command(Description = "Execute an HTTP request through the session's Electron Chromium stack.", Example = "Http 019b2b50-1000-7000-8000-000000000001 GET https://example.com")]
    public HttpCallView Http(
        Guid id,
        string method,
        string url,
        string? body = null,
        string? contentType = null,
        IReadOnlyDictionary<string, object?>? headers = null)
    {
        var httpMethod = new HttpMethod(method.Trim().ToUpperInvariant());
        using var request = new HttpRequestMessage(httpMethod, url);
        var effectiveHeaders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        if (headers is not null)
        {
            foreach (var pair in headers)
            {
                if (pair.Value is not null)
                    effectiveHeaders[pair.Key] = [pair.Value.ToString()!];
            }
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, string.IsNullOrWhiteSpace(contentType) ? "text/plain" : contentType);
            if (!effectiveHeaders.ContainsKey("Content-Type"))
                effectiveHeaders["Content-Type"] = [request.Content.Headers.ContentType!.ToString()];
        }

        using var response = _client.SendHttpAsync(id, request, effectiveHeaders, null, null).GetAwaiter().GetResult();
        var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        var previewLimit = Math.Min(bytes.Length, 4096);
        var preview = previewLimit == 0 ? "" : Encoding.UTF8.GetString(bytes, 0, previewLimit);
        return new HttpCallView
        {
            StatusCode = (int)response.StatusCode,
            ContentType = response.Content.Headers.ContentType?.ToString() ?? "",
            BodyBytes = bytes.Length,
            BodyPreview = preview
        };
    }

    public void Dispose() => _client.Dispose();
}
