$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('mezhs-integration-cancel-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null

try {
    $integrationProjects = @(Get-ChildItem -LiteralPath (Join-Path $root 'integrations') -Filter '*.csproj' -Recurse)
    if ($integrationProjects.Count -eq 0) { throw 'No integration projects were found.' }

    $integrationAssemblyNames = ($integrationProjects | ForEach-Object {
        [System.IO.Path]::GetFileNameWithoutExtension($_.Name)
    }) -join ';'

    $projectReferences = @(
        (Join-Path $root 'src\Mezhs.Integration.Abstractions\Mezhs.Integration.Abstractions.csproj'),
        (Join-Path $root 'src\Mezhs.Integration.Browser\Mezhs.Integration.Browser.csproj'),
        (Join-Path $root 'transports\Mezhs.Browser.Abstractions\Mezhs.Browser.Abstractions.csproj')
    ) + @($integrationProjects | Select-Object -ExpandProperty FullName)

    $referenceXml = ($projectReferences | Sort-Object -Unique | ForEach-Object {
        '    <ProjectReference Include="' + $_ + '" />'
    }) -join [Environment]::NewLine

    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
$referenceXml
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $temp 'Test.csproj') -Encoding UTF8

    @'
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Mezhs.Browser;
using Mezhs.Integrations;
using Mezhs.Integrations.Browser;

var tempRoot = args[0];
var integrationAssemblies = args[1]
    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(name =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
        if (!File.Exists(path))
            throw new InvalidOperationException($"Integration assembly '{name}' was not produced by its project reference.");
        return Assembly.LoadFrom(path);
    })
    .ToArray();

var registrations = integrationAssemblies
    .SelectMany(GetLoadableTypes)
    .Where(type => !type.IsAbstract && typeof(IntegrationBase).IsAssignableFrom(type))
    .SelectMany(type => type.GetCustomAttributes<IntegrationAttribute>()
        .Select(attribute => new Registration(attribute.Type, type)))
    .OrderBy(registration => registration.Name, StringComparer.Ordinal)
    .ToArray();

if (registrations.Length == 0)
    throw new InvalidOperationException("No integration registrations were discovered.");

foreach (var registration in registrations)
{
    await VerifyPreCancelledAsync(registration, tempRoot);
    await VerifyInFlightCancellationAsync(registration, tempRoot);
    if (typeof(BrowserIntegrationBase).IsAssignableFrom(registration.Type))
        await VerifyLimitsAsync(registration, tempRoot);
}

Console.WriteLine($"PASS: {registrations.Length} integration registrations honor cancellation; browser-backed integrations retain a shared host while cancelled operations release capacity.");

static async Task VerifyPreCancelledAsync(Registration registration, string tempRoot)
{
    await using var fixture = CreateFixture(registration, tempRoot, "pre");
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();

    var send = Send(fixture.Integration, CreateContext(fixture.Integration), cancellation.Token);
    await ExpectCancelledAsync(send, registration.Name, "pre-cancelled");
    fixture.Host.AssertAllTransportsDisposed(registration.Name, "pre-cancelled");
}

static async Task VerifyInFlightCancellationAsync(Registration registration, string tempRoot)
{
    await using var fixture = CreateFixture(registration, tempRoot, "flight");
    using var cancellation = new CancellationTokenSource();

    var turn = CreateContext(fixture.Integration);
    var send = Send(fixture.Integration, turn, cancellation.Token);
    var browserBacked = typeof(BrowserIntegrationBase).IsAssignableFrom(registration.Type);
    if (browserBacked)
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
    else if (send.IsCompleted)
    {
        await send;
        return;
    }

    var transportsBeforeCancel = fixture.Host.CreatedCount;
    if (!browserBacked)
    {
        cancellation.Cancel();
        await ExpectCancelledAsync(send, registration.Name, "in-flight");
        return;
    }

    // Different ChatIds overlap even while the first local turn is active.
    using var peerCancellation = new CancellationTokenSource();
    var peerSend = Send(fixture.Integration,
        CreateContext(fixture.Integration, "chat_peer"), peerCancellation.Token);
    await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
    if (peerSend.IsCompleted)
        throw new InvalidOperationException("Peer browser turn did not remain active.");

    var stop = await fixture.Integration.StopAsync(turn.Chat.Id, turn.Request.MessageId);
    if (stop != IntegrationStopOutcome.Attempted ||
        !fixture.Host.StopCalls.Any(call =>
            call.ChatId == turn.Chat.Id && call.MessageId == turn.Request.MessageId))
        throw new InvalidOperationException("Scoped Stop was not forwarded through the warm browser host.");
    if (peerSend.IsCompleted)
        throw new InvalidOperationException("Provider Stop unexpectedly completed peer chat B.");
    cancellation.Cancel();
    await ExpectCancelledAsync(send, registration.Name, "in-flight");
    if (peerSend.IsCompleted)
        throw new InvalidOperationException("Cancelling chat A unexpectedly stopped peer chat B.");
    if (fixture.Host.CreatedCount != transportsBeforeCancel)
        throw new InvalidOperationException("Cancellation restarted the shared browser host.");

    // The freed local permit admits a new turn while an unrelated chat runs.
    using var secondCancellation = new CancellationTokenSource();
    var secondSend = Send(fixture.Integration,
        CreateContext(fixture.Integration, "chat_after_cancel"), secondCancellation.Token);
    await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
    if (fixture.Host.CreatedCount != transportsBeforeCancel)
        throw new InvalidOperationException("Later send did not reuse the warm browser host.");

    secondCancellation.Cancel();
    await ExpectCancelledAsync(secondSend, registration.Name, "second in-flight");
    if (peerSend.IsCompleted)
        throw new InvalidOperationException("Cancelling another context stopped the peer.");
    peerCancellation.Cancel();
    await ExpectCancelledAsync(peerSend, registration.Name, "peer in-flight");
}

static async Task VerifyLimitsAsync(Registration registration, string root)
{
    // Default serial admission blocks a second ChatId, and cancelled waiters do not consume slots.
    await using (var fixture = CreateFixture(registration, root, "serial",
        new IntegrationLimits { MaxParallel = 1 }))
    {
        using var first = new CancellationTokenSource();
        using var waiting = new CancellationTokenSource();
        var a = Send(fixture.Integration, CreateContext(fixture.Integration, "a"), first.Token);
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
        var b = Send(fixture.Integration, CreateContext(fixture.Integration, "b"), waiting.Token);
        if (await fixture.Host.TryWaitForInvocationAsync(TimeSpan.FromMilliseconds(180)))
            throw new InvalidOperationException("MaxParallel=1 admitted an overlapping model send.");
        waiting.Cancel();
        await ExpectCancelledAsync(b, registration.Name, "queued waiting");
        first.Cancel();
        await ExpectCancelledAsync(a, registration.Name, "serial first");
        using var third = new CancellationTokenSource();
        var c = Send(fixture.Integration, CreateContext(fixture.Integration, "c"), third.Token);
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
        third.Cancel();
        await ExpectCancelledAsync(c, registration.Name, "after waiter");
    }
    // Explicit zero removes the parallel gate.
    await using (var fixture = CreateFixture(registration, root, "unlimited",
        new IntegrationLimits { MaxParallel = 0 }))
    {
        using var aToken = new CancellationTokenSource();
        using var bToken = new CancellationTokenSource();
        var a = Send(fixture.Integration, CreateContext(fixture.Integration, "u1"), aToken.Token);
        var b = Send(fixture.Integration, CreateContext(fixture.Integration, "u2"), bToken.Token);
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
        aToken.Cancel(); bToken.Cancel();
        await ExpectCancelledAsync(a, registration.Name, "unlimited first");
        await ExpectCancelledAsync(b, registration.Name, "unlimited second");
    }
    // Monotonic spacing serializes starts, not entire provider turn.
    await using (var fixture = CreateFixture(registration, root, "spacing",
        new IntegrationLimits { MaxParallel = 0, MinInterval = 350 }))
    {
        using var aToken = new CancellationTokenSource();
        using var bToken = new CancellationTokenSource();
        var a = Send(fixture.Integration, CreateContext(fixture.Integration, "s1"), aToken.Token);
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
        var b = Send(fixture.Integration, CreateContext(fixture.Integration, "s2"), bToken.Token);
        await fixture.Host.WaitForInvocationAsync(registration.Name, TimeSpan.FromSeconds(5));
        if (fixture.Host.InvocationGap < TimeSpan.FromMilliseconds(180))
            throw new InvalidOperationException("MinInterval did not space admitted sends.");
        aToken.Cancel(); bToken.Cancel();
        await ExpectCancelledAsync(a, registration.Name, "spaced first");
        await ExpectCancelledAsync(b, registration.Name, "spaced second");
    }
}

static Fixture CreateFixture(Registration registration, string tempRoot, string suffix,
    IntegrationLimits? limits = null)
{
    var root = Path.Combine(tempRoot, Sanitize(registration.Name) + "-" + suffix);
    Directory.CreateDirectory(root);
    var host = new ProbeHost(root);
    var connection = new IntegrationConnection(
        registration.Name,
        registration.Name,
        registration.Name,
        new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase),
        limits ?? new IntegrationLimits { MaxParallel = 2 });
    var integration = Activator.CreateInstance(registration.Type, connection, host) as IntegrationBase
        ?? throw new InvalidOperationException(
            $"Integration '{registration.Name}' must expose the standard (IntegrationConnection, IIntegrationHost) constructor so the integration contract can exercise it.");
    return new Fixture(integration, host);
}

static (ChatContext Chat, PromptRequest Request) CreateContext(
    IntegrationBase integration, string chatId = "chat_contract")
{
    var chat = new ChatContext(chatId, integration.Connection.Id, null,
        (_, _, _, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<ChatMessage>>([]);
        });
    var request = new PromptRequest(
        integration.CreateMessageId(), "cancellation contract probe", null, []);
    return (chat, request);
}

static Task<PromptResult> Send(
    IntegrationBase integration,
    (ChatContext Chat, PromptRequest Request) context,
    CancellationToken cancellationToken = default) =>
    integration.PromptAsync(context.Chat, context.Request, cancellationToken);

static async Task ExpectCancelledAsync(Task task, string integrationName, string phase)
{
    try
    {
        await task.WaitAsync(TimeSpan.FromSeconds(5));
    }
    catch (OperationCanceledException)
    {
        return;
    }
    catch (TimeoutException)
    {
        throw new InvalidOperationException(
            $"Integration '{integrationName}' did not terminate promptly for {phase} cancellation.");
    }

    throw new InvalidOperationException(
        $"Integration '{integrationName}' completed normally instead of honoring {phase} cancellation.");
}

static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
{
    try
    {
        return assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException ex)
    {
        return ex.Types.OfType<Type>();
    }
}

static string Sanitize(string value)
{
    foreach (var invalid in Path.GetInvalidFileNameChars())
        value = value.Replace(invalid, '_');
    return value;
}

sealed record Registration(string Name, Type Type);

sealed class Fixture(IntegrationBase integration, ProbeHost host) : IAsyncDisposable
{
    public IntegrationBase Integration { get; } = integration;
    public ProbeHost Host { get; } = host;

    public ValueTask DisposeAsync() => Integration.DisposeAsync();
}

sealed class ProbeHost(string root) : IBrowserIntegrationHost
{
    private readonly ConcurrentQueue<ProbeTransport> _transports = new();
    private readonly SemaphoreSlim _invocations = new(0);
    private readonly ConcurrentQueue<long> _times = new();
    public ConcurrentQueue<(string ChatId, string MessageId)> StopCalls { get; } = new();
    public TimeSpan InvocationGap { get { var values = _times.ToArray(); return values.Length < 2 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(values[0], values[1]); } }
    private int _createdCount;

    public int BrowserIdleMinutes => 60;
    public int CreatedCount => Volatile.Read(ref _createdCount);

    public string GetConnectionRoot(string connectionId)
    {
        var path = Path.Combine(root, connectionId);
        Directory.CreateDirectory(path);
        return path;
    }

    public IChatBrowserTransport CreateBrowserTransport()
    {
        var transport = new ProbeTransport(this);
        _transports.Enqueue(transport);
        Interlocked.Increment(ref _createdCount);
        return transport;
    }

    public async Task WaitForInvocationAsync(string integrationName, TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            await _invocations.WaitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"Browser-backed integration '{integrationName}' never reached its browser transport.");
        }
    }

    public Task<bool> TryWaitForInvocationAsync(TimeSpan timeout) => _invocations.WaitAsync(timeout);

    public void AssertAllTransportsDisposed(string integrationName, string phase)
    {
        var leaked = _transports.Where(transport => !transport.IsDisposed).ToArray();
        if (leaked.Length != 0)
            throw new InvalidOperationException(
                $"Integration '{integrationName}' left {leaked.Length} browser transport(s) alive after {phase} cancellation.");
    }

    internal void MarkInvoked() { _times.Enqueue(Stopwatch.GetTimestamp()); _invocations.Release(); }
    internal void MarkStopped(string chatId, string messageId) =>
        StopCalls.Enqueue((chatId, messageId));
}

sealed class ProbeTransport(ProbeHost host) : IChatBrowserTransport
{
    private int _disposed;

    public string Name => "CancellationProbe";
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public Task InitializeAsync(
        BrowserTransportOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public async Task<TResult> InvokeAsync<TResult>(
        string operation,
        object? arguments = null,
        CancellationToken cancellationToken = default)
    {
        host.MarkInvoked();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException("Cancellation probe unexpectedly resumed.");
    }

    // Typed account streams use the event-capable transport operation.
    // Keep this fake request pending until cancellation, as with InvokeAsync.
    public Task<TResult> InvokeWithEventsAsync<TResult>(
        string operation, object? arguments,
        Action<System.Text.Json.JsonElement> reportEvent,
        Action<BrowserOperationProgress>? reportProgress = null,
        CancellationToken cancellationToken = default) =>
        InvokeAsync<TResult>(operation, arguments, cancellationToken);

    public Task<BrowserStopOutcome> StopTurnAsync(string chatId, string messageId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        host.MarkStopped(chatId, messageId);
        return Task.FromResult(BrowserStopOutcome.Attempted);
    }

    public Task<string?> EnsureAuthorizedAsync(bool interactive, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>("cancellation-probe-account");
    }

    public Task ShowAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _disposed, 1);
        return ValueTask.CompletedTask;
    }
}
'@ | Set-Content -LiteralPath (Join-Path $temp 'Program.cs') -Encoding UTF8

    dotnet run --project (Join-Path $temp 'Test.csproj') -c Release -- $temp $integrationAssemblyNames
    if ($LASTEXITCODE -ne 0) { throw 'Integration cancellation contract failed.' }
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
