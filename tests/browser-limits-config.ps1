$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('mezhs-browser-limits-config-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp -Force | Out-Null

try {
    $apiProject = Join-Path $root 'src\Mezhs.Api\Mezhs.Api.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$apiProject" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $temp 'Test.csproj') -Encoding UTF8

    @'
using Mezhs.Configuration;
using Mezhs.Integrations;
using Mezhs.Integrations.ChatGpt;
using Mezhs.Services;
using Mezhs.Browser;
using Mezhs.Integrations.Browser;

var configPath = Path.Combine(args[0], "mezhs.yaml");
const string BaseConfig = """
    server:
      listen: http://127.0.0.1:5050
    connections:
      - id: account
        integration: chatgpt-web-account
    """;

IReadOnlyList<ConnectionOptions> Read(string limits)
{
    File.WriteAllText(configPath, BaseConfig + limits);
    MezhsOptions.Initialize(new ConfigSource(configPath));
    return MezhsOptions.Connections;
}

static void Assert(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

void Reject(string limits, string reason)
{
    var settings = Read(limits)[0].Limits;
    try { _ = settings.MaxParallel; _ = settings.MinInterval; }
    catch (OverflowException) { return; }
    throw new InvalidOperationException(reason);
}

void RejectConversion(string limits, string reason)
{
    var settings = Read(limits)[0].Limits;
    try { _ = settings.MaxParallel; }
    catch (FormatException) { return; }
    throw new InvalidOperationException(reason);
}

var defaults = Read("");
Assert(defaults[0].Limits.MaxParallel == 1 &&
       defaults[0].Limits.MinInterval == 0,
    "Omitted browser limits must default to maxParallel=1, spacing=0.");

var accountType = typeof(ChatGptAccountSettings);
var defaultSettings = (ChatGptAccountSettings)defaults[0].BindSettings(accountType);
Assert(!defaultSettings.TemporaryChat && defaultSettings.DefaultModel is null && defaultSettings.Workspace is null, "Absent settings must default to regular chat and null strings.");
var typed = new ConnectionOptions(new Configuration("id: typed\nintegration: chatgpt-web-account\nworkspace: '  Project  '\ndefaultModel: ' auto '\ntemporaryChat: true\nTemporaryChat: false\nunknown: ignored"));
var typedSettings = (ChatGptAccountSettings)typed.BindSettings(accountType);
Assert(typedSettings.TemporaryChat && typedSettings.Workspace == "Project" && typedSettings.DefaultModel == "auto", "Typed settings binding, normalization or case sensitivity changed.");
var disabled = new ConnectionOptions(new Configuration("temporaryChat: false\nworkspace: null\ndefaultModel: '   '"));
Assert(!((ChatGptAccountSettings)disabled.BindSettings(accountType)).TemporaryChat && disabled.BindSettings(typeof(ConnectionSettings)).DefaultModel is null, "Explicit false and blank settings must preserve defaults.");
var bad = new ConnectionOptions(new Configuration("temporaryChat: invalid"));
try { _ = bad.BindSettings(accountType); throw new Exception("Invalid Boolean accepted."); } catch (FormatException) { }
try { _ = typed.BindSettings(typeof(ConnectionSettings)); throw new Exception("Unsupported workspace accepted."); } catch (InvalidOperationException ex) when (ex.Message.Contains("workspace is not supported")) { }
var caseOnly = new ConnectionOptions(new Configuration("TemporaryChat: true"));
Assert(!((ChatGptAccountSettings)caseOnly.BindSettings(accountType)).TemporaryChat, "Incorrectly cased setting was accepted.");
Assert(!((ChatGptAccountSettings)defaults[0].BindSettings(accountType)).TemporaryChat, "Reinitialization changed captured settings.");

await using (var registry = new IntegrationRegistry(new[] { typed, new ConnectionOptions(new Configuration("id: regular\nintegration: mock\nunknown: ignored")) }, new SettingsProbeHost()))
{
    Assert(registry.Get("typed").Connection.Settings is ChatGptAccountSettings { TemporaryChat: true, Workspace: "Project", DefaultModel: "auto" }, "Registry did not bind declared provider settings before construction.");
    Assert(registry.Get("regular").Connection.Settings.GetType() == typeof(ConnectionSettings), "Default registration settings type changed.");
    var projection = System.Text.Json.JsonSerializer.SerializeToElement(registry.GetConnections());
    Assert(projection[0].GetProperty("workspace").GetString() == "Project" && projection[0].GetProperty("defaultModel").GetString() == "auto" && !projection[0].TryGetProperty("temporaryChat", out _), "Legacy connection projection changed.");
}

var unlimited = Read("""
    
        limits:
          maxParallel: 0
          minInterval: 0
    """);
Assert(unlimited[0].Limits.MaxParallel == 0 &&
       unlimited[0].Limits.MinInterval == 0,
    "Explicit zero must disable both browser limits.");

var bounded = Read("""
    
        limits:
          maxParallel: 3
          minInterval: 250
    """);
Assert(bounded[0].Limits.MaxParallel == 3 &&
       bounded[0].Limits.MinInterval == 250,
    "Configured browser limits were not parsed.");

Reject("""
    
        limits:
          maxParallel: -1
    """, "Negative maxParallel was accepted.");
Reject("""
    
        limits:
          minInterval: -1
    """, "Negative spacing was accepted.");
RejectConversion("""
    
        limits:
          maxParallel: unlimited
    """, "Nonnumeric limits did not fail through Convert.ChangeType.");
Assert(bounded[0].Limits.MaxParallel == 3 && defaults[0].Limits.MaxParallel == 1,
    "Reinitialization changed a captured connection.");
var ignored = Read("""
    
        limits:
          minIntervalBetweenStartsMs: 100
          unknown: ignored
    """);
Assert(ignored[0].Limits.MinInterval == 0, "Unused limit keys must be ignored.");
var nulls = Read("""

        limits:
          maxParallel: null
          minInterval: null
    """);
Assert(nulls[0].Limits.MaxParallel == 1 && nulls[0].Limits.MinInterval == 0,
    "Explicit null limits must use the same property defaults as omitted limits.");
var missingSection = Read("""

        limits: null
    """);
Assert(missingSection[0].Limits.MaxParallel == 1 && missingSection[0].Limits.MinInterval == 0,
    "Null limits section must use defaults.");
var memberProbe = new MemberProbe(new Configuration("idleMinutes: 7\nIdleMinutes: 9"));
Assert(memberProbe.IdleMinutes == 7 && memberProbe.ExplicitValue == 9,
    "Caller member lookup must use camel-case; explicit paths must remain case-sensitive.");
File.WriteAllText(configPath, "connections: [{id: one, name: same, integration: mock}, {id: two, name: same, integration: mock}]");
MezhsOptions.Initialize(new ConfigSource(configPath));
Assert(MezhsOptions.Connections.Select(item => item.Id).SequenceEqual(new[] { "one", "two" }) &&
       MezhsOptions.Connections.All(item => item.Name == "same"),
    "Duplicate display names with distinct IDs must be allowed.");
foreach (var yaml in new[] { "connections: null", "connections: []", "{}" })
{
    File.WriteAllText(configPath, yaml);
    MezhsOptions.Initialize(new ConfigSource(configPath));
    Assert(MezhsOptions.Connections.Count == 0, "Null, empty and missing connection collections must agree.");
}
var pathSource = new ConfigSource(configPath);
var configDirectory = Path.GetDirectoryName(Path.GetFullPath(configPath))!;
foreach (var path in new[] { @"data", @"..\data", @"\data", Path.GetPathRoot(configDirectory)! + "data", Path.GetPathRoot(Environment.CurrentDirectory)!.TrimEnd((char)92) + "data", Path.GetPathRoot(configDirectory)!.TrimEnd((char)92) + "data" })
{
    var expected = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(configDirectory, path));
    Assert(YamlConfig.ResolvePath(pathSource, path) == expected, $"Configuration path semantics changed for {path}.");
}
foreach (var (value, expected) in new (string, ushort)[] { ("null", 15), ("0", 0), ("65535", 65535) })
{
    File.WriteAllText(configPath, $"transport: {{idleMinutes: {value}}}");
    MezhsOptions.Initialize(pathSource);
    Assert(MezhsOptions.Transport.IdleMinutes == expected && MezhsOptions.Connections.Count == 0, "Unexpected idle timeout or empty connection behavior.");
}
foreach (var value in new[] { "-1", "65536" })
{
    File.WriteAllText(configPath, $"transport: {{idleMinutes: {value}}}");
    MezhsOptions.Initialize(pathSource);
    var rejected = false;
    try { _ = MezhsOptions.Transport.IdleMinutes; }
    catch (OverflowException) { rejected = true; }
    Assert(rejected, "Out-of-range idle timeout was accepted.");
}

var invalidScalar = new Configuration("value: not-a-number");
var conversionRejected = false;
try { _ = invalidScalar.GetValue<int?>("value"); }
catch (FormatException) { conversionRejected = true; }
Assert(conversionRejected, "Invalid scalar conversion did not surface a Convert.ChangeType FormatException.");

var original = new Configuration("section: { value: 1, missing: null, enabled: false }");
var section = original.GetSection("section")!;
var merged = original.Merge(new Configuration("section: { value: 2 }"));
var replaced = original.WithSection("section", new Configuration("value: 3"));
var updated = section.WithValue("value", "4");
Assert(section.GetValue<int>("value") == 1 && merged.GetValue<int>("section", "value") == 2 &&
       replaced.GetValue<int>("section", "value") == 3 && updated.GetValue<string>("value") == "4" &&
       section.Contains("missing") && section.GetValue<int?>("missing") is null && !section.Contains("absent") &&
       section.GetValue<bool?>("enabled") == false,
    "Configuration operations changed their inputs or lost null, missing or false semantics.");

MezhsOptions.Initialize(new ConfigSource(Path.Combine(args[1], "mezhs.yaml")));
var sample = MezhsOptions.Connections;
Assert(sample.Count == 4, "Sample configuration should define four browser providers.");
var account = sample.Single(connection => connection.Id == "chatgpt-sub");
Assert(account.Limits.MaxParallel == 2 && account.Limits.MinInterval == 5000,
    "ChatGPT account must allow two sends spaced by five seconds.");
foreach (var id in new[] { "chatgpt-guest", "gemini-guest", "grok-account" })
{
    var connection = sample.Single(item => item.Id == id);
    Assert(connection.Limits.MaxParallel == 1 && connection.Limits.MinInterval == 0,
        $"Connection '{id}' must explicitly preserve default limits.");
}

Console.WriteLine("PASS: Browser YAML limits defaults, explicit unlimited, bounded values, invalid values and configured provider limits.");

sealed class SettingsProbeHost : IBrowserIntegrationHost
{
    public int BrowserIdleMinutes => 0;
    public IChatBrowserTransport CreateBrowserTransport() => throw new InvalidOperationException("Configuration test must not open browser transport.");
    public string GetConnectionRoot(string connectionId) => throw new InvalidOperationException("Configuration test must not open provider storage.");
}

sealed class MemberProbe(Configuration config)
{
    public ushort IdleMinutes => config.GetMemberValue<ushort>()!;
    public ushort ExplicitValue => config.GetValue<ushort>("IdleMinutes")!;
}
'@ | Set-Content -LiteralPath (Join-Path $temp 'Program.cs') -Encoding UTF8

    dotnet run --project (Join-Path $temp 'Test.csproj') -c Release -- $temp $root
    if ($LASTEXITCODE -ne 0) { throw 'Browser limits config test failed.' }
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
