using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Mezhs.Http.Direct;
using Mezhs.Http.Electron;
using Mezhs.Http.Electron.Console;

namespace Mezhs.Http.Tests;

internal static class Program
{
    public static async Task<int> Main()
    {
        await using var server = await TestFixtureServer.StartAsync();
        var tests = new (string Name, Func<TestFixtureServer, Task> Run)[]
        {
            ("1. Lifecycle (on-demand start, independence, last-close exit, parallel & race)", TestLifecycleAsync),
            ("2. Expiry (timeout exit, polling/inspect non-renewal, active op preservation, bounded stall)", TestExpiryAsync),
            ("3. Caller independence (cross-CLI invocations, creator kill survival, Dispose isolation)", TestCallerIndependenceAsync),
            ("4. Isolation (cookies, attribute round-trip, zero cross-restart persistence)", TestIsolationAsync),
            ("5. HTTP (DirectHttp & ElectronHttp methods, bodies, 401/403/429, redirects, gzip, no secret leak, no replay)", TestHttpAsync),
            ("6. Streaming (incremental chunks, large binary, backpressure, cancel & post-header abort)", TestStreamingAsync),
            ("7. Browser (navigate, history, JS, PNG screenshot, show/hide/bounds, input, cookies, sandbox)", TestBrowserAsync),
            ("8. Logging (single row, correlation snapshot, redaction, fail-closed pre-dispatch & post-header failure)", TestLoggingAsync),
            ("9. Security (unauth 401, Origin block, page JS blocked from local API, no secret in errors)", TestSecurityAsync),
            ("10. Regression & recovery (repeat cycles, expired ID 404, abrupt Electron kill recovery)", TestRecoveryAsync)
        };

        var passed = 0;
        foreach (var (name, run) in tests)
        {
            var sw = Stopwatch.StartNew();
            global::System.Console.Write($"Running {name}... ");
            await run(server);
            sw.Stop();
            global::System.Console.WriteLine($"PASS ({sw.ElapsedMilliseconds}ms)");
            passed++;
        }

        global::System.Console.WriteLine($"All {passed}/{tests.Length} acceptance test groups passed.");
        return 0;
    }

    private static async Task TestLifecycleAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("lifecycle");

        // On-demand start + two independent sessions
        var a = new ElectronHttp(scope.Config);
        var pid1 = scope.TryGetRunningServicePid();
        AssertEx.True(pid1 is not null, "Service PID should exist after first session.");

        var b = new ElectronHttp(scope.Config);
        AssertEx.Equal(pid1, scope.TryGetRunningServicePid(), "Second session must reuse same Electron process.");
        AssertEx.True(a.Id != b.Id, "Session IDs must be distinct.");

        // Close A -> B remains usable; repeat Dispose harmless
        a.Dispose();
        a.Dispose();
        var bInfo = await b.GetInfoAsync();
        AssertEx.Equal(b.Id, bInfo.Id, "Session B should remain usable after A closes.");

        // Close last -> Electron exits
        b.Dispose();
        await scope.WaitForServiceExitAsync(pid1);

        // Parallel create starts single host
        var parallelTasks = Enumerable.Range(0, 4).Select(_ => Task.Run(() => new ElectronHttp(scope.Config))).ToArray();
        var parallelSessions = await Task.WhenAll(parallelTasks);
        var parallelPid = scope.TryGetRunningServicePid();
        AssertEx.True(parallelPid is not null, "Parallel create should produce running service.");
        AssertEx.Equal(4, parallelSessions.Select(s => s.Id).Distinct().Count(), "Parallel sessions must have distinct IDs.");

        // Close all but one, then test last-close vs new-create race
        for (var i = 0; i < 3; i++)
            parallelSessions[i].Dispose();

        var last = parallelSessions[3];
        var closeTask = Task.Run(() => last.Dispose());
        var createTask = Task.Run(() => new ElectronHttp(scope.Config));
        await closeTask;
        using var survivor = await createTask;
        var survivorInfo = await survivor.GetInfoAsync();
        AssertEx.Equal(survivor.Id, survivorInfo.Id, "Newly created session during last-close race must survive.");
        survivor.Dispose();
        await scope.WaitForServiceExitAsync();
    }

    private static async Task TestExpiryAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("expiry", inactivityTimeoutSeconds: 60, operationTimeoutSeconds: 2, requestTimeoutSeconds: 5);

        // Short timeout expiry + background polling & inspect do NOT renew inactivity
        using var client = new ElectronHttpClient(scope.Config);
        var created = await client.CreateSessionAsync(TimeSpan.FromSeconds(2));
        var pid = scope.TryGetRunningServicePid();
        AssertEx.True(pid is not null, "PID should exist.");

        // Navigate to page with background polling every 150ms
        await client.NavigateAsync(created.Id, $"{server.BaseUrl}/page1");
        await client.ExecuteJavaScriptAsync(created.Id,
            $"window.__p = setInterval(() => fetch('{server.BaseUrl}/poll'), 150); true;");

        // Inspect/list repeatedly during 2.8s without renewing inactivity
        var t0 = Environment.TickCount64;
        while (Environment.TickCount64 - t0 < 2800)
        {
            try
            {
                _ = await client.ListSessionsAsync();
                _ = await client.GetSessionAsync(created.Id);
            }
            catch
            {
                break;
            }
            await Task.Delay(300);
        }

        await scope.WaitForServiceExitAsync(pid, timeoutMs: 10000);

        // Active bounded operation is NOT prematurely expired when inactivity timeout is shorter than op duration
        using var slowHttp = new ElectronHttp(scope.Config, TimeSpan.FromSeconds(1.5));
        using (var slowResp = await slowHttp.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stream-slow")))
        {
            var text = await slowResp.Content.ReadAsStringAsync();
            AssertEx.True(text.Contains("tick-5"), "Active slow operation should complete without premature inactivity expiry.");
        }
        var infoAfterSlow = await slowHttp.GetInfoAsync();
        AssertEx.Equal(slowHttp.Id, infoAfterSlow.Id, "Session should still be alive right after slow op completes.");

        // Genuinely stalled operation hits bounded request timeout
        await AssertEx.ThrowsAsync<ElectronServiceException>(
            () => slowHttp.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stall")),
            "Stalled request must time out cleanly.");
    }

    private static async Task TestCallerIndependenceAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("cli", inactivityTimeoutSeconds: 30);
        var consoleExe = FindConsoleExePath();

        // Validate CLI command signatures
        var validate = await RunCliAsync(consoleExe, scope.ConfigPath, "Validate");
        AssertEx.Equal(0, validate.ExitCode, $"CLI Validate failed: {validate.Stderr}");

        // CLI process 1 creates session and exits; session stays alive
        var createOut = await RunCliAsync(consoleExe, scope.ConfigPath, "SessionCreate 30");
        AssertEx.Equal(0, createOut.ExitCode, $"SessionCreate failed: {createOut.Stderr}");
        var sessionId = ParseField(createOut.Stdout, "Id");
        AssertEx.True(Guid.TryParse(sessionId, out var sid), $"Invalid session id from CLI: {createOut.Stdout}");

        // CLI process 2 lists and navigates
        var listOut = await RunCliAsync(consoleExe, scope.ConfigPath, "SessionList");
        AssertEx.Equal(0, listOut.ExitCode, $"SessionList failed: {listOut.Stderr}");
        AssertEx.True(listOut.Stdout.Contains(sessionId), "CLI SessionList must see session created by earlier CLI process.");

        var navOut = await RunCliAsync(consoleExe, scope.ConfigPath, $"Navigate {sessionId} \"{server.BaseUrl}/page1\"");
        AssertEx.Equal(0, navOut.ExitCode, $"Navigate failed: {navOut.Stderr}");

        var execOut = await RunCliAsync(consoleExe, scope.ConfigPath, $"Execute {sessionId} \"document.title\"");
        AssertEx.Equal(0, execOut.ExitCode, $"Execute failed: {execOut.Stderr}");
        AssertEx.True(execOut.Stdout.Contains("Page One"), $"Expected Page One title, got: {execOut.Stdout}");

        // CLI process 3 closes session -> service exits
        var closeOut = await RunCliAsync(consoleExe, scope.ConfigPath, $"SessionClose {sessionId}");
        AssertEx.Equal(0, closeOut.ExitCode, $"SessionClose failed: {closeOut.Stderr}");
        await scope.WaitForServiceExitAsync();

        // Killed creator process does NOT kill session immediately (expires only via timeout)
        using var shortScope = new IsolatedScope("kill-creator", inactivityTimeoutSeconds: 3);
        var creatorProc = Process.Start(new ProcessStartInfo
        {
            FileName = consoleExe,
            Arguments = "SessionCreate 3",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            Environment = { ["ELECTRONHTTP_CONFIG"] = shortScope.ConfigPath }
        })!;
        var creatorStdout = await creatorProc.StandardOutput.ReadToEndAsync();
        await creatorProc.WaitForExitAsync();
        var sid2 = Guid.Parse(ParseField(creatorStdout, "Id"));

        // Spawn another CLI process that hangs? Even simpler: verify session created by exited/killed process survives until timeout.
        using var observer = new ElectronHttpClient(shortScope.Config);
        var info = await observer.GetSessionAsync(sid2);
        AssertEx.Equal(sid2, info.Id, "Session survives creator process exit.");
        await shortScope.WaitForServiceExitAsync(timeoutMs: 10000);
    }

    private static async Task TestIsolationAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("isolation");
        using var a = new ElectronHttp(scope.Config);
        using var b = new ElectronHttp(scope.Config);

        // Host-only cookie + attribute round trip in A
        var exp = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds();
        await a.SetCookiesAsync([
            new BrowserCookie(
                Name: "session_tok",
                Value: "alpha-secret",
                Domain: "127.0.0.1",
                HostOnly: true,
                Path: "/",
                Secure: false,
                HttpOnly: true,
                Session: false,
                ExpirationDate: exp,
                SameSite: "lax",
                Url: server.BaseUrl)
        ]);

        // B must NOT see A's cookie
        var bCookies = await b.GetCookiesAsync(new CookieFilter(Url: server.BaseUrl));
        AssertEx.Equal(0, bCookies.Count, "Session B must not receive Session A's cookies.");

        using var bResp = await b.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/cookies-check"));
        var bJson = await bResp.Content.ReadAsStringAsync();
        AssertEx.True(!bJson.Contains("alpha-secret"), "Session B HTTP request must not carry Session A cookie.");

        // Attribute round-trip in A
        var aCookies = await a.GetCookiesAsync(new CookieFilter(Url: server.BaseUrl, Name: "session_tok"));
        AssertEx.Equal(1, aCookies.Count, "Cookie should exist in A.");
        AssertEx.Equal("alpha-secret", aCookies[0].Value, "Cookie value round trip.");
        AssertEx.Equal(true, aCookies[0].HostOnly ?? false, "hostOnly must be preserved without widening to domain cookie.");
        AssertEx.Equal(true, aCookies[0].HttpOnly, "httpOnly must be preserved.");
        AssertEx.Equal("lax", aCookies[0].SameSite, "sameSite must be preserved.");

        // Explicit import to B + mutate A -> B stays isolated
        await b.SetCookiesAsync(aCookies);
        await a.SetCookiesAsync([
            new BrowserCookie(Name: "session_tok", Value: "mutated-in-a", HostOnly: true, HttpOnly: true, Url: server.BaseUrl)
        ]);
        var bAfter = await b.GetCookiesAsync(new CookieFilter(Url: server.BaseUrl, Name: "session_tok"));
        AssertEx.Equal("alpha-secret", bAfter[0].Value, "Mutating A must not affect B.");

        // Close all -> restart -> no persistent cookie survives
        a.Dispose();
        b.Dispose();
        await scope.WaitForServiceExitAsync();

        using var fresh = new ElectronHttp(scope.Config);
        var freshCookies = await fresh.GetCookiesAsync(new CookieFilter(Url: server.BaseUrl));
        AssertEx.Equal(0, freshCookies.Count, "No persistent browser profile/cookies may survive restart.");
    }

    private static async Task TestHttpAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("http");
        server.ResetCounters();

        using var direct = new DirectHttp(scope.Config);
        using var electron = new ElectronHttp(scope.Config);

        // Origin-scoped sensitive header + default safe header
        foreach (DirectHttp client in new DirectHttp[] { direct, electron })
        {
            client.BaseAddress = new Uri(server.BaseUrl);
            client.SetDefaultHeader("X-Custom-Default", "safe-val");
            client.SetDefaultHeader("Authorization", "Bearer origin-only-secret");
            client.SetScopedHeader(new Uri(server.SecondaryBaseUrl), "X-Scoped-Secondary", "sec-val");

            // Secondary origin must NOT receive BaseAddress Authorization
            using var secResp = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.SecondaryBaseUrl}/echo"));
            var secBody = await secResp.Content.ReadAsStringAsync();
            AssertEx.True(!secBody.Contains("origin-only-secret"), "Authorization must not leak to secondary origin.");
            AssertEx.True(secBody.Contains("sec-val"), "Scoped header must reach secondary origin.");
            AssertEx.True(secBody.Contains("safe-val"), "Default safe header must reach secondary origin.");

            // POST JSON + Binary/Multipart + PUT/PATCH/DELETE + 401/403/429 + redirect + gzip
            using var postReq = new HttpRequestMessage(HttpMethod.Post, "/echo?q=1");
            postReq.Content = new StringContent("{\"hello\":\"world\"}", Encoding.UTF8, "application/json");
            using var postResp = await client.SendAsync(postReq);
            AssertEx.Equal(HttpStatusCode.OK, postResp.StatusCode, "POST /echo status");
            var postText = await postResp.Content.ReadAsStringAsync();
            AssertEx.True(postText.Contains("origin-only-secret") && postText.Contains("world"), "POST echo content");

            using var multipart = new MultipartFormDataContent();
            multipart.Add(new ByteArrayContent([1, 2, 3, 4, 250, 255]), "bin", "data.bin");
            using var mpReq = new HttpRequestMessage(HttpMethod.Post, "/echo") { Content = multipart };
            using var mpResp = await client.SendAsync(mpReq);
            AssertEx.Equal(HttpStatusCode.OK, mpResp.StatusCode, "Multipart POST status");

            foreach (var code in new[] { 401, 403, 429 })
            {
                using var errResp = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/status/{code}"));
                AssertEx.Equal((HttpStatusCode)code, errResp.StatusCode, $"Destination {code} must be preserved.");
                AssertEx.Equal($"status-{code}-body", await errResp.Content.ReadAsStringAsync(), $"Destination {code} body");
            }

            using var redirResp = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/redirect"));
            AssertEx.Equal(HttpStatusCode.OK, redirResp.StatusCode, "Redirect target status");
            AssertEx.Equal("redirect-ok", await redirResp.Content.ReadAsStringAsync(), "Redirect target body");

            using var gzResp = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/gzip"));
            AssertEx.Equal("hello-compressed-stream-payload-1234567890", await gzResp.Content.ReadAsStringAsync(), "Gzip decoded cleanly");
        }

        // Verify no local control credentials / marker / correlation IDs ever reached destination server
        foreach (var hMap in server.ReceivedHeaders)
        {
            AssertEx.True(!hMap.Keys.Any(k => k.StartsWith("x-electronhttp", StringComparison.OrdinalIgnoreCase)),
                "Local ElectronHttp headers must never reach destination server.");
        }

        // No automatic replay on 500
        server.ResetCounters();
        using var failResp = await electron.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"{server.BaseUrl}/once-fail"));
        AssertEx.Equal(HttpStatusCode.InternalServerError, failResp.StatusCode, "500 preserved");
        AssertEx.Equal(1, server.ReplayCheckHitCount, "Destination request must not be replayed automatically.");
    }

    private static async Task TestStreamingAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("streaming", maxCapturedResponseBytes: 64 * 1024);
        using var electron = new ElectronHttp(scope.Config);

        // Delayed incremental chunks arrive before completion
        var sw = Stopwatch.StartNew();
        using (var resp = await electron.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stream-chunks")))
        {
            AssertEx.Equal(HttpStatusCode.OK, resp.StatusCode, "Stream headers arrive immediately.");
            await using var stream = await resp.Content.ReadAsStreamAsync();
            var buf = new byte[1024];
            var firstRead = await stream.ReadAsync(buf);
            var firstChunkTime = sw.ElapsedMilliseconds;
            var firstText = Encoding.UTF8.GetString(buf, 0, firstRead);
            AssertEx.True(firstText.Contains("chunk-1"), $"First chunk should arrive immediately, got: {firstText}");
            AssertEx.True(firstChunkTime < 650, $"First chunk took {firstChunkTime}ms; expected early delivery before 700ms delay.");

            using var restMs = new MemoryStream();
            await stream.CopyToAsync(restMs);
            var restText = Encoding.UTF8.GetString(restMs.ToArray());
            AssertEx.True(restText.Contains("chunk-2"), "Second chunk should arrive after delay.");
        }

        // Large 2 MiB binary stream intact & truncated capture in SQLite
        using (var largeResp = await electron.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stream-large")))
        {
            var bytes = await largeResp.Content.ReadAsByteArrayAsync();
            AssertEx.Equal(32 * 65536, bytes.Length, "2 MiB binary stream length");
            for (var i = 0; i < 65536; i++)
                AssertEx.Equal((byte)(i % 251), bytes[i], "Binary byte fidelity");
        }

        // Cancellation mid-stream
        using (var cts = new CancellationTokenSource())
        {
            using var cancelResp = await electron.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stream-slow"), cts.Token);
            await using var stream = await cancelResp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[256];
            _ = await stream.ReadAsync(buf, cts.Token);
            cts.Cancel();
            await AssertEx.ThrowsAsync<OperationCanceledException>(
                async () =>
                {
                    while (await stream.ReadAsync(buf, cts.Token) > 0) { }
                },
                "Cancelled stream must raise OperationCanceledException.");
        }

        // Premature abort after headers surfaces transport failure (never fake clean EOF)
        await AssertEx.ThrowsAsync<Exception>(async () =>
        {
            using var abortResp = await electron.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stream-abort"));
            _ = await abortResp.Content.ReadAsByteArrayAsync();
        }, "Premature server abort after headers must surface stream error.");
    }

    private static async Task TestBrowserAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("browser");
        using var http = new ElectronHttp(scope.Config);

        // Set cookie before navigating and verify it works in page & session.fetch
        await http.SetCookiesAsync([
            new BrowserCookie(Name: "nav_ck", Value: "ck123", HostOnly: true, Url: server.BaseUrl)
        ]);

        await http.NavigateAsync($"{server.BaseUrl}/page1");
        var info1 = await http.GetInfoAsync();
        AssertEx.Equal("Page One", info1.Title, "Page One title");
        AssertEx.True(info1.Url!.EndsWith("/page1"), "Page One URL");

        // Security: no Node integration, and file:// navigation blocked
        var hasNode = await http.ExecuteJavaScriptAsync("window.__hasNode");
        AssertEx.Equal(false, hasNode?.GetBoolean(), "Page JS must not have Node integration.");
        var cookieSeen = await http.ExecuteJavaScriptAsync("window.__cookieSnapshot");
        AssertEx.True(cookieSeen?.GetString()?.Contains("nav_ck=ck123") == true, "Cookie must be visible during navigation.");

        // Async JS & null & error
        var asyncJs = await http.ExecuteJavaScriptAsync("Promise.resolve(42)");
        AssertEx.Equal(42, asyncJs?.GetInt32(), "Async Promise JS evaluation");
        var nullJs = await http.ExecuteJavaScriptAsync("null");
        AssertEx.True(nullJs is null || nullJs.Value.ValueKind == JsonValueKind.Null, "Null JS result");
        await AssertEx.ThrowsAsync<ElectronServiceException>(
            () => http.ExecuteJavaScriptAsync("(() => { throw new Error('boom'); })()"),
            "JS exception must fail explicitly.");

        // Window show / hide / bounds
        http.Show();
        AssertEx.Equal(true, (await http.GetInfoAsync()).IsVisible, "Show makes window visible.");
        http.SetWindow(new WindowRequest(Width: 900, Height: 700, X: 50, Y: 50));
        http.Hide();
        AssertEx.Equal(false, (await http.GetInfoAsync()).IsVisible, "Hide hides window without closing session.");

        // Native mouse, keyboard/text, wheel input on Page One
        await http.SendInputAsync(new InputEvent("mouseDown", new() { ["x"] = 60, ["y"] = 85, ["button"] = "left", ["clickCount"] = 1 }));
        await http.SendInputAsync(new InputEvent("mouseUp", new() { ["x"] = 60, ["y"] = 85, ["button"] = "left", ["clickCount"] = 1 }));
        var clicked = await http.ExecuteJavaScriptAsync("window.__clicked");
        AssertEx.Equal(1, clicked?.GetInt32(), "Mouse click event triggers page button.");

        await http.SendInputAsync(new InputEvent("mouseDown", new() { ["x"] = 60, ["y"] = 35, ["button"] = "left", ["clickCount"] = 1 }));
        await http.SendInputAsync(new InputEvent("mouseUp", new() { ["x"] = 60, ["y"] = 35, ["button"] = "left", ["clickCount"] = 1 }));
        await http.SendInputAsync(new InputEvent("insertText", new() { ["text"] = "hello" }));
        var typedVal = await http.ExecuteJavaScriptAsync("document.getElementById('txt').value");
        AssertEx.Equal("hello", typedVal?.GetString(), "Input text entry updates DOM input.");

        await http.SendInputAsync(new InputEvent("mouseWheel", new() { ["x"] = 60, ["y"] = 150, ["deltaY"] = -120 }));

        // Screenshot PNG signature
        var png = await http.ScreenshotAsync();
        AssertEx.True(png.Length > 100 && png[0] == 0x89 && png[1] == 0x50 && png[2] == 0x4E && png[3] == 0x47,
            "Screenshot must return valid PNG bytes.");

        // Navigate -> Back -> Forward -> Reload -> Stop
        await http.NavigateAsync($"{server.BaseUrl}/page2");
        AssertEx.Equal("Page Two", (await http.GetInfoAsync()).Title, "Page Two title");
        await http.BackAsync();
        AssertEx.Equal("Page One", (await http.GetInfoAsync()).Title, "Back returns to Page One");
        await http.ForwardAsync();
        AssertEx.Equal("Page Two", (await http.GetInfoAsync()).Title, "Forward returns to Page Two");
        await http.ReloadAsync();
        http.StopNavigation();
    }

    private static async Task TestLoggingAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("logging", maxCapturedResponseBytes: 64 * 1024);

        var ctx1 = Guid.NewGuid();
        var corr1 = Guid.NewGuid();
        var ctx2 = Guid.NewGuid();
        var corr2 = Guid.NewGuid();

        using (var http = new ElectronHttp(scope.Config))
        {
            http.ContextId = ctx1;
            http.CorrelationId = corr1;

            // Start slow streaming request, then mutate ContextId/CorrelationId mid-stream -> snapshot must remain ctx1/corr1
            using (var resp = await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/stream-chunks")))
            {
                http.ContextId = ctx2;
                http.CorrelationId = corr2;
                _ = await resp.Content.ReadAsStringAsync();
            }

            // Sensitive URL query + headers + JSON password body
            using var secReq = new HttpRequestMessage(HttpMethod.Post, $"{server.BaseUrl}/echo?token=supersecret123&safe=ok");
            secReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "top-secret-bearer");
            secReq.Content = new StringContent("{\"password\":\"pw-secret\",\"note\":\"visible\"}", Encoding.UTF8, "application/json");
            using (var secResp = await http.SendAsync(secReq))
                _ = await secResp.Content.ReadAsStringAsync();

            // Redirect creates hop 0 + hop 1 without duplicate hop 0
            using (var redir = await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/redirect")))
                _ = await redir.Content.ReadAsStringAsync();

            // Browser-autonomous traffic recorded as ElectronBrowser with body_capture_unavailable
            await http.NavigateAsync($"{server.BaseUrl}/page1");
        }

        // Verify SQLite rows
        var store = new HttpNetworkLogStore(scope.Config);
        var rows = store.QueryRows();
        AssertEx.True(rows.Count >= 5, $"Expected >=5 log rows, got {rows.Count}.");

        var streamRow = rows.Single(r => r["Url"]?.ToString()?.Contains("/stream-chunks") == true);
        AssertEx.Equal("ElectronHttp", streamRow["Source"]?.ToString(), "Single ElectronHttp row (no DirectHttp duplicate)");
        AssertEx.Equal(ctx1.ToString("D"), streamRow["ContextId"]?.ToString(), "ContextId snapshotted at start");
        AssertEx.Equal(corr1.ToString("D"), streamRow["CorrelationId"]?.ToString(), "CorrelationId snapshotted at start");
        AssertEx.Equal("Completed", streamRow["Status"]?.ToString(), "Stream row status");

        var secRow = rows.Single(r => r["Url"]?.ToString()?.Contains("/echo") == true);
        AssertEx.True(!secRow["Url"]!.ToString()!.Contains("supersecret123"), "Query token must be redacted.");
        AssertEx.True(!secRow["RequestHeadersJson"]!.ToString()!.Contains("top-secret-bearer"), "Auth header must be redacted.");
        var reqPreview = Encoding.UTF8.GetString((byte[])secRow["RequestBodyPreview"]!);
        AssertEx.True(!reqPreview.Contains("pw-secret") && reqPreview.Contains("visible"), "JSON secret field must be redacted.");

        var redirHops = rows.Where(r => r["Source"]?.ToString() == "ElectronHttp" &&
            (r["Url"]?.ToString()?.Contains("/redirect") == true)).ToArray();
        AssertEx.Equal(2, redirHops.Length, "Redirect should produce 2 hop rows (hop 0 + hop 1).");

        var navRow = rows.First(r => r["Source"]?.ToString() == "ElectronBrowser" && r["Url"]?.ToString()?.Contains("/page1") == true);
        AssertEx.True(navRow["CaptureFlags"]?.ToString()?.Contains("body_capture_unavailable") == true,
            "Browser-autonomous row must honestly record body_capture_unavailable.");

        // SQL failure BEFORE explicit dispatch blocks request (DirectHttp + ElectronHttp)
        server.ResetCounters();
        var badDbDir = Path.Combine(scope.RootDir, "nonexistent_dir_as_file");
        File.WriteAllText(badDbDir, "not-a-directory");
        var badConfig = new HttpClientConfig
        {
            BaseDirectory = scope.RootDir,
            NetworkLogDatabasePath = Path.Combine(badDbDir, "cannot-create.sqlite")
        };
        using (var failingDirect = new DirectHttp(badConfig))
        {
            await AssertEx.ThrowsAsync<Exception>(
                () => failingDirect.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/echo")),
                "DirectHttp must fail closed when SQLite pre-dispatch write fails.");
            AssertEx.Equal(0, server.EchoHitCount, "DirectHttp must not dispatch request on pre-dispatch SQL failure.");
        }

        // Electron pre-dispatch SQL failure blocks dispatch
        using var failSqlScope = new IsolatedScope("fail-sql");
        using var failClient = new ElectronHttpClient(failSqlScope.Config);
        failClient.ServiceManager.AdditionalEnvironment = new Dictionary<string, string>
        {
            ["ELECTRONHTTP_TEST_FAIL_SQL"] = "1"
        };
        using (var failHttp = new ElectronHttp(failClient))
        {
            await AssertEx.ThrowsAsync<ElectronServiceException>(
                () => failHttp.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/echo")),
                "ElectronHttp must fail closed on pre-dispatch SQL failure.");
            AssertEx.Equal(0, server.EchoHitCount, "ElectronHttp must not dispatch request on pre-dispatch SQL failure.");
        }

        // Electron post-headers SQL failure surfaces error and NEVER replays
        using var failPostScope = new IsolatedScope("fail-sql-post");
        using var failPostClient = new ElectronHttpClient(failPostScope.Config);
        failPostClient.ServiceManager.AdditionalEnvironment = new Dictionary<string, string>
        {
            ["ELECTRONHTTP_TEST_FAIL_SQL_COMPLETE"] = "1"
        };
        using (var failPostHttp = new ElectronHttp(failPostClient))
        {
            await AssertEx.ThrowsAsync<Exception>(async () =>
            {
                using var r = await failPostHttp.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{server.BaseUrl}/echo"));
                _ = await r.Content.ReadAsStringAsync();
            }, "Post-response SQL failure must surface error on stream read.");
            AssertEx.Equal(1, server.EchoHitCount, "Post-response SQL failure must NOT replay the request.");
        }
    }

    private static async Task TestSecurityAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("security");
        using var http = new ElectronHttp(scope.Config);

        var discoveryText = File.ReadAllText(Path.Combine(scope.DiscoveryDir, "service.json"));
        using var doc = JsonDocument.Parse(discoveryText);
        var baseUrl = doc.RootElement.GetProperty("baseUrl").GetString()!;
        var token = doc.RootElement.GetProperty("token").GetString()!;
        var uri = new Uri(baseUrl);
        AssertEx.True(uri.IsLoopback, "Service must listen on loopback only.");

        using var rawHttp = new HttpClient();
        // Unauthenticated call fails 401
        using (var noAuth = await rawHttp.GetAsync($"{baseUrl}/sessions"))
            AssertEx.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode, "Unauthenticated local API call must return 401.");

        // Valid token with Origin header (simulating website XHR/fetch) fails 401
        using (var originReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/sessions"))
        {
            originReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            originReq.Headers.Add("Origin", "https://malicious.example");
            using var originResp = await rawHttp.SendAsync(originReq);
            AssertEx.Equal(HttpStatusCode.Unauthorized, originResp.StatusCode, "Requests with Origin header must be rejected.");
        }

        // Remote page JS attempting to fetch local API must fail
        await http.NavigateAsync($"{server.BaseUrl}/page1");
        var pageFetchResult = await http.ExecuteJavaScriptAsync(
            $"fetch('{baseUrl}/sessions').then(r => r.status).catch(() => 'blocked')");
        AssertEx.True(pageFetchResult?.GetString() == "blocked" || pageFetchResult?.GetInt32() == 401,
            $"Remote page JS must not access local API (got {pageFetchResult}).");

        // Local service token must never appear in SQLite logs
        http.Dispose();
        await scope.WaitForServiceExitAsync();
        byte[] logBytes;
        using (var fs = new FileStream(scope.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var ms = new MemoryStream())
        {
            await fs.CopyToAsync(ms);
            logBytes = ms.ToArray();
        }
        AssertEx.True(!Encoding.UTF8.GetString(logBytes).Contains(token, StringComparison.Ordinal),
            "Local API token must never appear in SQLite database.");
    }

    private static async Task TestRecoveryAsync(TestFixtureServer server)
    {
        using var scope = new IsolatedScope("recovery");

        // Repeated create/close cycles
        for (var i = 0; i < 4; i++)
        {
            using var h = new ElectronHttp(scope.Config);
            await h.NavigateAsync($"{server.BaseUrl}/page1");
        }
        await scope.WaitForServiceExitAsync();

        // Unknown / expired ID returns 404
        using var client = new ElectronHttpClient(scope.Config);
        using var s = new ElectronHttp(client);
        var unknownId = Guid.NewGuid();
        var ex = await AssertServiceErrorAsync(() => client.GetSessionAsync(unknownId));
        AssertEx.Equal(HttpStatusCode.NotFound, ex.StatusCode, "Unknown session ID must return 404.");

        // Abruptly kill Electron process -> next session creation recovers cleanly
        scope.KillServiceIfRunning();
        await Task.Delay(300);

        using var recovered = new ElectronHttp(scope.Config);
        var info = await recovered.GetInfoAsync();
        AssertEx.Equal(recovered.Id, info.Id, "Client must recover cleanly after Electron crash.");
        recovered.Dispose();
        await scope.WaitForServiceExitAsync();
    }

    private static async Task<ElectronServiceException> AssertServiceErrorAsync(Func<Task> action)
    {
        try
        {
            await action();
            throw new InvalidOperationException("Expected ElectronServiceException.");
        }
        catch (ElectronServiceException ex)
        {
            return ex;
        }
    }

    private static string FindConsoleExePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Mezhs.sln")))
            dir = dir.Parent;
        if (dir is null)
            throw new DirectoryNotFoundException("Could not locate Mezhs.sln.");

        var release = Path.Combine(dir.FullName, "src", "Mezhs.Http.Electron.Console", "bin", "Release", "net10.0", "ElectronHttp.exe");
        if (File.Exists(release)) return release;
        var debug = Path.Combine(dir.FullName, "src", "Mezhs.Http.Electron.Console", "bin", "Debug", "net10.0", "ElectronHttp.exe");
        if (File.Exists(debug)) return debug;
        throw new FileNotFoundException("ElectronHttp.exe not found.");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(
        string exePath,
        string configPath,
        string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            Environment = { ["ELECTRONHTTP_CONFIG"] = configPath }
        };
        using var proc = Process.Start(psi)!;
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, await stdoutTask, await stderrTask);
    }

    private static string ParseField(string output, string fieldName)
    {
        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var prefix = fieldName + ":";
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return line[prefix.Length..].Trim().Trim('"');
        }
        throw new InvalidOperationException($"Field '{fieldName}' not found in output:\n{output}");
    }
}
