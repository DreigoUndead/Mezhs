using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Mezhs.Http.Direct;
using Mezhs.Http.Electron;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Mezhs.Http.Tests;

internal sealed class TestFixtureServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private WebApplication _secondaryApp = null!;

    public int EchoHitCount => _echoHits;
    public int ReplayCheckHitCount => _replayHits;
    private int _echoHits;
    private int _replayHits;
    public ConcurrentQueue<Dictionary<string, string[]>> ReceivedHeaders { get; } = new();

    private TestFixtureServer(WebApplication app)
    {
        _app = app;
    }

    public string BaseUrl => _app.Urls.Single();
    public string SecondaryBaseUrl => _secondaryApp.Urls.Single();

    public void ResetCounters()
    {
        Interlocked.Exchange(ref _echoHits, 0);
        Interlocked.Exchange(ref _replayHits, 0);
        while (ReceivedHeaders.TryDequeue(out _)) { }
    }

    public static async Task<TestFixtureServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");

        var server = new TestFixtureServer(app);

        app.MapMethods("/echo", ["GET", "POST", "PUT", "PATCH", "DELETE"], async (HttpContext ctx) =>
        {
            Interlocked.Increment(ref server._echoHits);
            var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in ctx.Request.Headers)
                headers[h.Key] = h.Value.Select(v => v ?? "").ToArray();
            server.ReceivedHeaders.Enqueue(headers);

            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms);
            var bodyBytes = ms.ToArray();

            return Results.Json(new
            {
                method = ctx.Request.Method,
                path = ctx.Request.Path.Value,
                query = ctx.Request.QueryString.Value,
                headers,
                bodyBase64 = Convert.ToBase64String(bodyBytes),
                bodyText = Encoding.UTF8.GetString(bodyBytes)
            });
        });

        app.MapGet("/status/{code:int}", (int code) =>
            Results.Text($"status-{code}-body", "text/plain", statusCode: code));

        app.MapGet("/redirect", () => Results.Redirect("/redirect-target", permanent: false));
        app.MapGet("/redirect-target", () => Results.Text("redirect-ok", "text/plain"));

        app.MapGet("/gzip", async (HttpContext ctx) =>
        {
            ctx.Response.Headers["Content-Encoding"] = "gzip";
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            var payload = Encoding.UTF8.GetBytes("hello-compressed-stream-payload-1234567890");
            await using var gz = new GZipStream(ctx.Response.Body, CompressionLevel.Optimal, leaveOpen: true);
            await gz.WriteAsync(payload);
            await gz.FlushAsync();
        });

        app.MapGet("/stream-chunks", async (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/event-stream";
            await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("data: chunk-1\n\n"));
            await ctx.Response.Body.FlushAsync();
            await Task.Delay(700, ctx.RequestAborted);
            await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("data: chunk-2\n\n"));
            await ctx.Response.Body.FlushAsync();
        });

        app.MapGet("/stream-slow", async (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/octet-stream";
            for (var i = 0; i < 6; i++)
            {
                await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes($"tick-{i}\n"));
                await ctx.Response.Body.FlushAsync();
                await Task.Delay(450, ctx.RequestAborted);
            }
        });

        app.MapGet("/stream-large", async (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/octet-stream";
            var block = new byte[65536];
            for (var i = 0; i < block.Length; i++)
                block[i] = (byte)(i % 251);
            for (var n = 0; n < 32; n++) // 2 MiB
            {
                await ctx.Response.Body.WriteAsync(block);
            }
        });

        app.MapGet("/stream-abort", async (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength = 10000;
            await ctx.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("partial-data"));
            await ctx.Response.Body.FlushAsync();
            ctx.Abort();
        });

        app.MapGet("/stall", async (HttpContext ctx) =>
        {
            await Task.Delay(15000, ctx.RequestAborted);
            return Results.Text("never");
        });

        app.MapPost("/once-fail", () =>
        {
            Interlocked.Increment(ref server._replayHits);
            return Results.Text("server-failure", "text/plain", statusCode: 500);
        });

        app.MapGet("/cookies-check", (HttpContext ctx) =>
        {
            var cookies = ctx.Request.Cookies.ToDictionary(k => k.Key, v => v.Value);
            return Results.Json(new { cookies, cookieHeader = ctx.Request.Headers.Cookie.ToString() });
        });

        app.MapGet("/page1", () => Results.Content("""
            <!doctype html>
            <html>
            <head><title>Page One</title></head>
            <body>
              <h1>Page One</h1>
              <input id="txt" type="text" style="position:fixed;left:20px;top:20px;width:200px;height:30px;" />
              <button id="btn" style="position:fixed;left:20px;top:70px;width:120px;height:30px;" onclick="window.__clicked = (window.__clicked || 0) + 1;">Click Me</button>
              <div id="scrollBox" style="position:fixed;left:20px;top:120px;width:200px;height:100px;overflow:auto;">
                <div style="height:800px;">Scrollable Content</div>
              </div>
              <a id="next" href="/page2">Go Page Two</a>
              <script>
                window.__hasNode = (typeof require !== 'undefined') || (typeof process !== 'undefined');
                window.__cookieSnapshot = document.cookie;
              </script>
            </body>
            </html>
            """, "text/html"));

        app.MapGet("/page2", () => Results.Content("""
            <!doctype html>
            <html>
            <head><title>Page Two</title></head>
            <body><h1>Page Two</h1></body>
            </html>
            """, "text/html"));

        app.MapGet("/poll", () => Results.Json(new { ok = true }));

        var secBuilder = WebApplication.CreateSlimBuilder();
        secBuilder.Logging.ClearProviders();
        var secondary = secBuilder.Build();
        secondary.Urls.Add("http://127.0.0.1:0");
        secondary.MapGet("/echo", (HttpContext ctx) =>
        {
            var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in ctx.Request.Headers)
                headers[h.Key] = h.Value.Select(v => v ?? "").ToArray();
            return Results.Json(new { headers });
        });

        await app.StartAsync();
        await secondary.StartAsync();

        server._secondaryApp = secondary;
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await _secondaryApp.DisposeAsync();
    }
}

internal sealed class IsolatedScope : IDisposable
{
    public string RootDir { get; }
    public string ConfigPath { get; }
    public string DatabasePath { get; }
    public string DiscoveryDir { get; }
    public HttpClientConfig Config { get; }

    public IsolatedScope(
        string name,
        int inactivityTimeoutSeconds = 60,
        int operationTimeoutSeconds = 30,
        int requestTimeoutSeconds = 30,
        int maxCapturedResponseBytes = 512 * 1024)
    {
        RootDir = Path.Combine(Path.GetTempPath(), $"mezhs-http-test-{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootDir);
        ConfigPath = Path.Combine(RootDir, "http.config.json");
        DatabasePath = Path.Combine(RootDir, "test-network.sqlite");
        DiscoveryDir = Path.Combine(RootDir, "discovery");

        var raw = new
        {
            networkLogDatabasePath = "test-network.sqlite",
            discoveryDirectory = "discovery",
            maxCapturedRequestBodyBytes = 65536,
            maxCapturedResponseBodyBytes = maxCapturedResponseBytes,
            defaultInactivityTimeoutSeconds = inactivityTimeoutSeconds,
            defaultOperationTimeoutSeconds = operationTimeoutSeconds,
            defaultRequestTimeoutSeconds = requestTimeoutSeconds,
            maxHeaderMetadataBytes = 65536,
            maxExecuteResultBytes = 1048576
        };
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(raw, new JsonSerializerOptions { WriteIndented = true }));
        Config = HttpConfigLoader.Load(ConfigPath);
    }

    public int? TryGetRunningServicePid()
    {
        var file = Path.Combine(DiscoveryDir, "service.json");
        if (!File.Exists(file)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("pid", out var pidEl))
                return pidEl.GetInt32();
        }
        catch { }
        return null;
    }

    public async Task WaitForServiceExitAsync(int? knownPid = null, int timeoutMs = 15000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            var pid = knownPid ?? TryGetRunningServicePid();
            var discoveryGone = !File.Exists(Path.Combine(DiscoveryDir, "service.json"));
            var processGone = pid is null || !IsPidAlive(pid.Value);
            if (discoveryGone && processGone)
                return;
            await Task.Delay(100);
        }
        throw new TimeoutException("ElectronHttp service did not exit within expected timeout.");
    }

    private static bool IsPidAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public void KillServiceIfRunning()
    {
        var pid = TryGetRunningServicePid();
        if (pid is not null)
        {
            try
            {
                using var proc = Process.GetProcessById(pid.Value);
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { }
        }
    }

    public void Dispose()
    {
        KillServiceIfRunning();
        try
        {
            if (Directory.Exists(RootDir))
                Directory.Delete(RootDir, recursive: true);
        }
        catch { }
    }
}

internal static class AssertEx
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Assertion failed: {message}");
    }

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Assertion failed ({message}): expected '{expected}', actual '{actual}'.");
    }

    public static async Task ThrowsAsync<TEx>(Func<Task> action, string message) where TEx : Exception
    {
        try
        {
            await action();
        }
        catch (TEx)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Assertion failed ({message}): expected {typeof(TEx).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new InvalidOperationException($"Assertion failed ({message}): expected {typeof(TEx).Name}, but no exception was thrown.");
    }
}
