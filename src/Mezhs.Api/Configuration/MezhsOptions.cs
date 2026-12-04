using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

namespace Mezhs.Configuration;

public static class MezhsOptions
{
    private const int DefaultVersion = 1;
    private const string DefaultListen = "http://127.0.0.1:5050";
    private const string DefaultElectron = "electron";
    private const int DefaultIdleMinutes = 15;
    private const string DefaultStorageRoot = "data";
    private static Configuration? _config;
    private static ConfigSource? _source;
    private static Configuration Config => _config ?? throw new InvalidOperationException("Core configuration has not been initialized.");

    public static void Initialize(ConfigSource source)
    {
        source = source with { Path = Path.GetFullPath(source.Path) };
        var candidate = YamlConfig.LoadOverridableYaml(source);
        Validate(candidate, source);
        _source = source;
        _config = candidate;
    }

    public static int Version => Config.GetValue<int?>("version") ?? DefaultVersion;
    public static IReadOnlyList<ConnectionOptions> Connections => Array.AsReadOnly(Config.GetSections("connections").Select(section => new ConnectionOptions(section)).ToArray());
    public static IReadOnlyDictionary<string, object?> Extensions => new ReadOnlyDictionary<string, object?>(Config.GetValue<Dictionary<string, object?>>("extensions") ?? new());

    public static class Server
    {
        public static string Listen => Config.GetValue<string>("server", "listen") ?? DefaultListen;
    }

    public static class Transport
    {
        public static string Type => Config.GetValue<string>("transport", "type") ?? DefaultElectron;
        public static int IdleMinutes => Config.GetValue<int?>("transport", "idleMinutes") ?? DefaultIdleMinutes;
        public static string ElectronDirectory => YamlConfig.ResolvePath(_source!, Config.GetValue<string>("transport", "electronDirectory") ?? DefaultElectron);
    }

    public static class Storage
    {
        public static string Root => YamlConfig.ResolvePath(_source!, Config.GetValue<string>("storage", "root") ?? DefaultStorageRoot);
    }

    private static void Validate(Configuration candidate, ConfigSource source)
    {
        candidate.ValidateKeys("version", "server", "transport", "storage", "connections", "extensions");
        candidate.GetSection("server")?.ValidateKeys("listen");
        candidate.GetSection("transport")?.ValidateKeys("type", "idleMinutes", "electronDirectory");
        candidate.GetSection("storage")?.ValidateKeys("root");
        _ = candidate.GetValue<Dictionary<string, object?>>("extensions");
        foreach (var keys in new string[][] { ["version"], ["server", "listen"], ["transport", "type"], ["transport", "idleMinutes"], ["transport", "electronDirectory"], ["storage", "root"], ["extensions"] })
            if (candidate.Contains(keys) && candidate.GetValue<object>(keys) is null)
                throw new InvalidOperationException($"{string.Join(".", keys)} cannot be null.");
        var version = candidate.GetValue<int?>("version") ?? DefaultVersion;
        if (version != 1)
            throw new InvalidOperationException($"Unsupported config version {version}.");
        var listenValue = candidate.GetValue<string>("server", "listen") ?? DefaultListen;
        if (!Uri.TryCreate(listenValue, UriKind.Absolute, out var listen) || (listen.Scheme != Uri.UriSchemeHttp && listen.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("server.listen must be an absolute HTTP or HTTPS URL.");
        if (!string.Equals(candidate.GetValue<string>("transport", "type") ?? DefaultElectron, "electron", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The cross-platform API host currently supports transport.type: electron.");
        if ((candidate.GetValue<int?>("transport", "idleMinutes") ?? DefaultIdleMinutes) < 0)
            throw new InvalidOperationException("transport.idleMinutes cannot be negative.");
        _ = YamlConfig.ResolvePath(source, candidate.GetValue<string>("storage", "root") ?? DefaultStorageRoot);
        _ = YamlConfig.ResolvePath(source, candidate.GetValue<string>("transport", "electronDirectory") ?? DefaultElectron);
        var connections = candidate.GetSections("connections").Select(section => new ConnectionOptions(section)).ToArray();
        if (connections.Length == 0)
            throw new InvalidOperationException("At least one connection must be configured.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var connection in connections)
        {
            if (!ids.Add(connection.Id))
                throw new InvalidOperationException($"Duplicate connection id '{connection.Id}'.");
            if (!names.Add(connection.Name))
                throw new InvalidOperationException($"Duplicate connection name '{connection.Name}'.");
        }
    }
}

public sealed class ConnectionOptions
{
    public ConnectionOptions(Configuration config)
    {
        config.ValidateKeys("id", "name", "integration", "workspace", "defaultModel", "limits");
        Id = config.GetValue<string>("id")?.Trim() ?? string.Empty;
        if (!Regex.IsMatch(Id, "^[A-Za-z0-9_-]+$"))
            throw new InvalidOperationException($"Connection id '{Id}' must contain only letters, numbers, '-' or '_'.");
        Name = NormalizeOptional(config.GetValue<string>("name")) ?? Id;
        Integration = NormalizeOptional(config.GetValue<string>("integration")) ?? throw new InvalidOperationException($"Integration is required on connection '{Id}'.");
        Workspace = NormalizeOptional(config.GetValue<string>("workspace"));
        DefaultModel = NormalizeOptional(config.GetValue<string>("defaultModel"));
        Limits = new ConnectionLimitsOptions(config.GetSection("limits") ?? new Configuration("{}"));
        if (Limits.MaxParallel < 0 || Limits.MinInterval < 0)
            throw new InvalidOperationException($"Connection '{Id}' limits must be nonnegative integers.");
    }

    public string Id { get; }
    public string Name { get; }
    public string Integration { get; }
    public string? Workspace { get; }
    public string? DefaultModel { get; }
    public ConnectionLimitsOptions Limits { get; }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class ConnectionLimitsOptions
{
    public ConnectionLimitsOptions(Configuration config)
    {
        config.ValidateKeys("maxParallel", "minInterval");
        foreach (var key in new[] { "maxParallel", "minInterval" })
            if (config.Contains(key) && config.GetValue<int?>(key) is null)
                throw new InvalidOperationException($"limits.{key} cannot be null.");
        MaxParallel = config.GetValue<int?>("maxParallel") ?? 1;
        MinInterval = config.GetValue<int?>("minInterval") ?? 0;
    }
    public int MaxParallel { get; }
    public int MinInterval { get; }
}
