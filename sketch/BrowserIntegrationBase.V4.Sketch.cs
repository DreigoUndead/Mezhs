// Browser base sketch V4 — synchronous integration boundary; uncompiled.
//
// Proposed shared ApiIntegrationBase contract:
// - Call lazily creates Http and configures it once. Publish the new transport before
//   ConfigureHttp so a failure in session-header initialization can be handled on
//   that same session. Dispose it if initialization/recovery ultimately fails.
// - ConfigureHttp sets BaseAddress and ordinary origin-scoped default headers.
// - Call applies RequestHeaders to provider-origin requests before endpoint-specific
//   headers. SendUnchecked uses transport defaults + endpoint headers only, so the
//   session endpoint can obtain credentials using cookies without an old bearer.
// - Call invokes the ONE OnError(error) for pre-response provider-call failures.
//   Returning normally allows one fresh attempt of the failed call. Base.OnError
//   throws. External signed file transfers propagate errors without login recovery.
// - ResetHttp disposes the transport and clears it. Terminal disposal does the same.
//   Do not automatically resubmit an accepted stream or ambiguous transport failure.
// - ConnectionCredentials.Load/Save are proposed common connection storage hooks.
// - Login and OpenBrowser are explicit user actions, not preparation on ordinary calls.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using Mezhs.Http.Direct;
using Mezhs.Http.Electron;

namespace Mezhs.Integrations;

public abstract class BrowserEndpointCollection(IntegrationConnection config, string origin)
    : EndpointCollection(config, origin)
{
    public virtual string Login => throw new NotSupportedException("Login is not supported.");
    public virtual Endpoint? Session => null;
    public virtual bool IsAuthenticationCookie(string name) => false;
    public virtual IReadOnlyDictionary<string, string> AuthenticationHeaders(JsonObject session) =>
        new Dictionary<string, string>();
}

public abstract class BrowserIntegrationBase(IntegrationConnection connection, BrowserEndpointCollection endpoints)
    : ApiIntegrationBase(connection, endpoints)
{
    protected new BrowserEndpointCollection Endpoints => (BrowserEndpointCollection)base.Endpoints;
    protected ElectronHttp Browser => (ElectronHttp)Http;

    protected override IReadOnlyDictionary<string, string> RequestHeaders { get; set; } =
        new Dictionary<string, string>();

    protected override DirectHttp CreateHttp() => new ElectronHttp();

    protected override void ConfigureHttp(DirectHttp http)
    {
        base.ConfigureHttp(http);
        RequestHeaders = new Dictionary<string, string>();

        var cookies = ConnectionCredentials.Load<BrowserCookie[]>(Connection.Id) ?? [];
        if (cookies.Length == 0) return;

        var browser = (ElectronHttp)http;
        browser.SetCookies(cookies);
        if (ReadHeaders(browser))
        {
            var renewed = AuthenticationCookies(browser);
            if (!cookies.ToHashSet().SetEquals(renewed))
                ConnectionCredentials.Save(Connection.Id, renewed);
        }
    }

    protected override void OnError(Exception error)
    {
        if (error is HttpRequestException http && IsUnauthorized(http.StatusCode))
            Login();
        else if (error is ElectronServiceException { Code: "session_not_found" })
            ResetHttp(); // Electron rejects this before sending the upstream request.
        else
            base.OnError(error);
    }

    private static bool IsUnauthorized(HttpStatusCode? status) => status == HttpStatusCode.Unauthorized;

    private bool ReadHeaders(ElectronHttp browser)
    {
        if (Endpoints.Session is not { } endpoint) return true; // Cookie-only provider.

        using var response = SendUnchecked(endpoint, browser);
        if (IsUnauthorized(response.StatusCode)) return false; // Credential lookup, not a second recovery handler.
        response.EnsureSuccessStatusCode();
        RequestHeaders = Endpoints.AuthenticationHeaders(ReadJson<JsonObject>(response));
        return RequestHeaders.Count != 0;
    }

    private BrowserCookie[] AuthenticationCookies(ElectronHttp browser) => browser
        .GetCookies(new CookieFilter(Url: Endpoints.Origin.AbsoluteUri))
        .Where(c => Endpoints.IsAuthenticationCookie(c.Name)).ToArray();

    public void OpenBrowser()
    {
        var browser = Browser;
        browser.Show();
        browser.NavigateAsync(Endpoints.Origin.AbsoluteUri).GetAwaiter().GetResult();
    }

    public void Login()
    {
        var url = Endpoints.Login; // Unsupported login throws, including guest integrations.
        var browser = Browser;
        BrowserCookie[] previous = [];
        browser.Show();
        try
        {
            browser.NavigateAsync(url).GetAwaiter().GetResult();
            while (IsAlive)
            {
                var cookies = AuthenticationCookies(browser);
                if (cookies.Length != 0 && !SameCookies(previous, cookies))
                {
                    previous = cookies;
                    if (ReadHeaders(browser))
                    {
                        ConnectionCredentials.Save(Connection.Id, AuthenticationCookies(browser));
                        return;
                    }
                }
                Thread.Sleep(500);
            }
            throw new OperationCanceledException();
        }
        finally
        {
            if (IsAlive) browser.Hide();
        }
    }

    private static bool SameCookies(BrowserCookie[] a, BrowserCookie[] b) =>
        a.Select(c => (c.Name, c.Domain, c.Path, c.Value)).ToHashSet()
            .SetEquals(b.Select(c => (c.Name, c.Domain, c.Path, c.Value)));
}
