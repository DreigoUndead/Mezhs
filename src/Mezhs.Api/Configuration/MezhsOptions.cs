using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

namespace Mezhs.Configuration;

public static class MezhsOptions
{
    private static Configuration? _config;
    private static ConfigSource? _source;
    private static Configuration Config => _config ?? throw new InvalidOperationException("Core configuration has not been initialized.");
    private static ConfigSource Source => _source ?? throw new InvalidOperationException("Core configuration has not been initialized.");

    public static void Initialize(ConfigSource source)
    {
        source = source with { Path = Path.GetFullPath(source.Path) };
        var candidate = YamlConfig.LoadOverridableYaml(source);
        candidate.ValidateKeys("version", "server", "transport", "storage", "connections", "extensions");
        candidate.GetSection("server")?.ValidateKeys("listen");
        candidate.GetSection("transport")?.ValidateKeys("type", "idleMinutes", "electronDirectory");
        candidate.GetSection("storage")?.ValidateKeys("root");

        _ = candidate.GetSections("connections").Select(section => new ConnectionOptions(section)).ToArray();

        _source = source;
        _config = candidate;
    }

    public static int Version => Config.GetValue<int?>("version") ?? 1;
    public static IReadOnlyList<ConnectionOptions> Connections => Array.AsReadOnly(Config.GetSections("connections").Select(section => new ConnectionOptions(section)).ToArray());
    public static IReadOnlyDictionary<string, object?> Extensions => new ReadOnlyDictionary<string, object?>(Config.GetValue<Dictionary<string, object?>?>("extensions") ?? new());

    public static class Server
    {
        public static string Listen => Config.GetValue<string?>("server", "listen") ?? "http://127.0.0.1:5050";
    }

    public static class Transport
    {
        public static string Type => Config.GetValue<string?>("transport", "type") ?? "electron";
        public static int IdleMinutes => Config.GetValue<int?>("transport", "idleMinutes") ?? 15;
        public static string ElectronDirectory => YamlConfig.ResolvePath(Source, Config.GetValue<string?>("transport", "electronDirectory") ?? "electron");
    }

    public static class Storage
    {
        public static string Root => YamlConfig.ResolvePath(Source, Config.GetValue<string?>("storage", "root") ?? "data");
    }

}

public class ConnectionOptions(Configuration config)
{
    public virtual string Id { get; } = ReadId(config.ValidateKeys("id", "name", "integration", "workspace", "defaultModel", "limits"));
    private string? ConfiguredName { get; } = NormalizeOptional(config.GetValue<string?>("name"));
    public virtual string Name => ConfiguredName ?? Id;
    public virtual string Integration { get; } = NormalizeOptional(config.GetValue<string?>("integration"))
        ?? throw new InvalidOperationException($"Integration is required on connection '{config.GetValue<string?>("id")}'.");
    public virtual string? Workspace { get; } = NormalizeOptional(config.GetValue<string?>("workspace"));
    public virtual string? DefaultModel { get; } = NormalizeOptional(config.GetValue<string?>("defaultModel"));
    public virtual ConnectionLimitsOptions Limits { get; } = new(config.GetSection("limits") ?? new Configuration("{}"));

    private static string ReadId(Configuration config)
    {
        var id = config.GetValue<string?>("id")?.Trim() ?? string.Empty;
        if (!Regex.IsMatch(id, "^[A-Za-z0-9_-]+$"))
            throw new InvalidOperationException($"Connection id '{id}' must contain only letters, numbers, '-' or '_'.");
        return id;
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class ConnectionLimitsOptions(Configuration config)
{
    public virtual int MaxParallel { get; } = Nonnegative(config.ValidateKeys("maxParallel", "minInterval").GetValue<int?>("maxParallel") ?? 1, "maxParallel");
    public virtual int MinInterval { get; } = Nonnegative(config.GetValue<int?>("minInterval") ?? 0, "minInterval");

    private static int Nonnegative(int value, string name) =>
        value >= 0 ? value : throw new InvalidOperationException($"limits.{name} must be nonnegative.");
}
