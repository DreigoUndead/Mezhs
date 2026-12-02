param([switch]$OwnershipOnly)
# Verifies Grok account login, semantic mode propagation, and local-history reconstruction.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('mezhs-grok-account-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null

try {
    $grokProject = Join-Path $root 'integrations\Mezhs.Integrations.Grok\Mezhs.Integrations.Grok.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$grokProject" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $temp 'Test.csproj') -Encoding UTF8

    @'
using System.Text.Json;
using Mezhs.Browser;
using Mezhs.Integrations;
using Mezhs.Integrations.Browser;
using Mezhs.Integrations.Grok;

var root = Path.Combine(Path.GetTempPath(), "mezhs-grok-account-flow", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    await TestSessionOwnershipAsync(Path.Combine(root, "ownership"));
    Console.WriteLine("PASS: T2 browser session ownership and diagnostics regressions");
    if (args.Contains("--ownership-only")) return;
    await TestAutomaticLoginAsync(Path.Combine(root, "automatic"));
    await TestExplicitLoginAsync(Path.Combine(root, "explicit"));
    await TestLocalHistoryAsync(Path.Combine(root, "history"));
    Console.WriteLine("PASS: Grok account login, semantic requested-mode handling, and local-history reconstruction are correct.");
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { }
}

static IntegrationConnection Connection() => new(
    "grok-account",
    "Grok Account",
    "grok-web-account",
    new Dictionary<string, string?>());

// Always exercise the new typed PromptAsync API. The actual provider determines
// the current/selected model when its browser reply lacks executed-model metadata.
static Task<PromptResult> Send(
    GrokAccountIntegration integration,
    string? remoteChatUrl = null,
    IReadOnlyList<ChatMessage>? history = null) =>
    integration.PromptAsync(
        new ChatContext("chat", integration.Connection.Id, null,
            (_, _, _, token) =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult<IReadOnlyList<ChatMessage>>(history ?? []);
            },
            remoteChatUrl: remoteChatUrl, restoreConversation: true),
        new PromptRequest(integration.CreateMessageId(), "hello", "expert", []));

static async Task TestAutomaticLoginAsync(string root)
{
    var host = new FakeHost(root, authorized: false);
    await using var integration = new GrokAccountIntegration(Connection(), host);
    var result = await Send(integration);

    Assert(result.Text == "ok", "message did not continue after login");
    Assert(result.Model == "expert", "Grok must report the selected model when execution metadata is absent");
    Assert(host.LastArguments?.GetProperty("model").GetString() == "expert",
        "selected Grok mode was not passed to the provider");
    Assert(host.Authorized, "Grok automatic login did not authorize the shared host.");
    Assert(host.Initializations.Count == 1, "Grok automatic login restarted the browser host.");
    Assert(!host.Initializations[0].ShowBrowser && !host.Initializations[0].RequireAuthorization,
        "Grok shared host should initialize hidden and authorize through its own operation.");
    Assert(host.ActiveTransports == 1, "Authorized Grok browser host was not retained.");
    Assert(host.Operations.SequenceEqual(["getModels", "newChat"]), "Grok did not discover and send after login");
}

static async Task TestExplicitLoginAsync(string root)
{
    var host = new FakeHost(root, authorized: false);
    await using var integration = new GrokAccountIntegration(Connection(), host);
    await integration.LoginAsync();

    Assert(host.Authorized, "Grok explicit login did not authorize the shared browser host.");
    Assert(host.Initializations.Count == 1, "Grok explicit login created multiple hosts.");
    Assert(host.ActiveTransports == 1, "Grok explicit login discarded the warm shared host.");
}

static async Task TestLocalHistoryAsync(string root)
{
    var host = new FakeHost(root, authorized: true);
    await using var integration = new GrokAccountIntegration(Connection(), host);
    var now = DateTimeOffset.UtcNow;
    var history = new[]
    {
        new ChatMessage("old-user", "grok-account", "user", "old question", true, now.AddMinutes(-2), "fast"),
        new ChatMessage("old-assistant", "grok-account", "assistant", "old answer", true, now.AddMinutes(-1))
    };
    var result = await Send(integration, "https://grok.com/c/existing", history);

    Assert(result.RemoteChatUrl == "https://grok.com/c/test", "Grok chat URL was not returned");
    Assert(result.Model == "expert", "Grok should return its current/selected mode as an unverified fallback");
    Assert(host.Operations.SequenceEqual(["getModels", "newChat"]),
        "stored remote Grok state incorrectly switched back to a continuation operation");
    Assert(host.LastArguments?.GetProperty("model").GetString() == "expert",
        "selected Grok mode was not passed to the semantic request");
    var prompt = host.LastArguments?.GetProperty("prompt").GetString() ?? string.Empty;
    Assert(prompt.Contains("old question", StringComparison.Ordinal), "local Grok prompt lost prior user history");
    Assert(prompt.Contains("old answer", StringComparison.Ordinal), "local Grok prompt lost prior assistant history");
    Assert(prompt.Contains("hello", StringComparison.Ordinal), "local Grok prompt lost current user message");
    Assert(!host.LastArguments?.TryGetProperty("chatUrl", out _) ?? true,
        "semantic Grok request still depends on stored remote chat URL");
}

static async Task TestSessionOwnershipAsync(string root)
{
    var host = new FakeHost(root, authorized: true);
    var integration = new GrokAccountIntegration(Connection(), host);
    try
    {
        Assert(host.ActiveTransports == 0, "constructing Grok account unexpectedly opened a browser");
        var method = typeof(BrowserIntegrationBase).GetMethod("CreateAccountSession",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var first = (BrowserAccountSession)method.Invoke(integration, null)!;
        var second = (BrowserAccountSession)method.Invoke(integration, null)!;
        Assert(ReferenceEquals(first, second), "Grok CreateAccountSession created duplicate sessions");

        var snapshot = await integration.DiagnoseAsync("snapshot", JsonSerializer.SerializeToElement(new { }));
        Assert(snapshot.GetProperty("snapshot").GetBoolean(), "Grok snapshot diagnostics failed");
        Assert(host.ActiveTransports == 1 && host.Initializations.Count == 1,
            "Grok snapshot did not initialize exactly one authorized transport");
        await integration.OpenBrowserAsync();
        Assert(host.ShowCount == 1 && host.Initializations.Count == 1,
            "opening Grok account browser created an extra transport");
        var send = await Send(integration);
        Assert(send.Text == "ok", "Grok sending failed after diagnostics");
        await integration.GetModelsAsync();
        await Send(integration);
        Assert(host.Operations.SequenceEqual(["$diagnostics/snapshot", "getModels", "newChat", "newChat"]),
            "Grok diagnostics, send, and models did not share the transport");
        host.AccountMarker = "other-account";
        await Send(integration);
        Assert(host.Operations.Skip(4).SequenceEqual(["getModels", "newChat"]),
            "Grok reused the model catalog from the previous account");
        Assert(host.ActiveTransports == 1 && host.Initializations.Count == 1,
            "Grok reused operations created another browser transport");
    }
    finally
    {
        await integration.DisposeAsync();
    }
    Assert(host.ActiveTransports == 0, "Grok account dispose leaked the browser");
    await integration.DisposeAsync();
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class FakeHost(string root, bool authorized) : IBrowserIntegrationHost
{
    public int BrowserIdleMinutes => 0;
    public List<BrowserTransportOptions> Initializations { get; } = [];
    public List<string> Operations { get; } = [];
    public JsonElement? LastArguments { get; set; }
    public int ActiveTransports { get; set; }
    public int ShowCount { get; set; }
    public bool Authorized { get; set; } = authorized;
    public string AccountMarker { get; set; } = "test-account";

    public string GetConnectionRoot(string connectionId)
    {
        var path = Path.Combine(root, connectionId);
        Directory.CreateDirectory(path);
        return path;
    }

    public IChatBrowserTransport CreateBrowserTransport()
    {
        ActiveTransports++;
        return new FakeTransport(this);
    }
}

sealed class FakeTransport(FakeHost host) : IChatBrowserTransport
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private bool _disposed;

    public string Name => "Fake";

    public Task InitializeAsync(
        BrowserTransportOptions options,
        CancellationToken cancellationToken = default)
    {
        host.Initializations.Add(options);
        if (options.RequireAuthorization && !options.ShowBrowser && !host.Authorized)
            throw new BrowserAuthorizationRequiredException("Authorization required.");
        if (options.RequireAuthorization && options.ShowBrowser)
            host.Authorized = true;
        return Task.CompletedTask;
    }

    public Task<string?> EnsureAuthorizedAsync(bool interactive, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!host.Authorized)
        {
            if (!interactive)
                throw new BrowserAuthorizationRequiredException("Authorization required.");
            host.Authorized = true;
        }
        return Task.FromResult<string?>(host.AccountMarker);
    }

    public Task<TResult> InvokeAsync<TResult>(
        string operation,
        object? arguments = null,
        CancellationToken cancellationToken = default)
    {
        host.Operations.Add(operation);
        if (operation == "$diagnostics/snapshot")
            return Task.FromResult(JsonSerializer.Deserialize<TResult>("{\"snapshot\":true}", JsonOptions)!);
        if (operation == "getModels")
            return Task.FromResult(JsonSerializer.Deserialize<TResult>(
                """{"models":[{"id":"expert","name":"Expert"}],"defaultModelId":"expert"}""", JsonOptions)!);
        host.LastArguments = JsonSerializer.SerializeToElement(arguments, JsonOptions);
        var json = JsonSerializer.Serialize(new
        {
            text = "ok",
            chatUrl = "https://grok.com/c/test"
        }, JsonOptions);
        return Task.FromResult(JsonSerializer.Deserialize<TResult>(json, JsonOptions)!);
    }

    public Task ShowAsync(CancellationToken cancellationToken = default)
    {
        host.ShowCount++;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            host.ActiveTransports--;
        }
        return ValueTask.CompletedTask;
    }
}
'@ | Set-Content -LiteralPath (Join-Path $temp 'Program.cs') -Encoding UTF8

    if ($OwnershipOnly) {
    dotnet run --project (Join-Path $temp 'Test.csproj') -c Release -- --ownership-only
    } else {
    dotnet run --project (Join-Path $temp 'Test.csproj') -c Release
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Grok account flow test failed with exit code $LASTEXITCODE."
    }
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
