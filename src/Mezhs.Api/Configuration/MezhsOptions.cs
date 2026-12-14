using Mezhs.Integrations;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

namespace Mezhs.Configuration;

public static class MezhsOptions
{
    private static Configuration Config { get; set; } = null!;
    private static ConfigSource Source { get; set; } = null!;

    public static void Initialize(ConfigSource source)
    {
        source = source with { Path = Path.GetFullPath(source.Path) };
        Config = YamlConfig.LoadOverridableYaml(source);
        Source = source;
    }

    public static IReadOnlyList<ConnectionOptions> Connections => Array.AsReadOnly(
        Config.GetSections(Configuration.MemberKey(nameof(Connections))).Select(section => new ConnectionOptions(section)).ToArray());
    public static IReadOnlyDictionary<string, object?> Extensions => new ReadOnlyDictionary<string, object?>(Config.GetMemberValue<Dictionary<string, object?>?>() ?? new());

    public static class Server
    {
        public static string Listen => Config.GetMemberSection(nameof(Server)).GetMemberValue<string?>() ?? "http://127.0.0.1:5050";
    }

    public static class Transport
    {
        public static ushort IdleMinutes => Config.GetMemberSection(nameof(Transport)).GetMemberValue<ushort?>() ?? 15;
        public static string ElectronDirectory => YamlConfig.ResolvePath(Source, Config.GetMemberSection(nameof(Transport)).GetMemberValue<string?>() ?? "electron");
    }

    public static class Storage
    {
        public static string Root => YamlConfig.ResolvePath(Source, Config.GetMemberSection(nameof(Storage)).GetMemberValue<string?>() ?? "data");
    }
}

public class ConnectionOptions(Configuration config)
{
    public virtual string Id
    {
        get
        {
            var id = config.GetMemberValue<string?>()?.Trim() ?? string.Empty;
            return Regex.IsMatch(id, "^[A-Za-z0-9_-]+$")
                ? id : throw new InvalidOperationException($"Connection id '{id}' must contain only letters, numbers, '-' or '_'.");
        }
    }

    public virtual string Name => NormalizeOptional(config.GetMemberValue<string?>()) ?? Id;
    public virtual string Integration => NormalizeOptional(config.GetMemberValue<string?>())
        ?? throw new InvalidOperationException($"Integration is required on connection '{Id}'.");
    public ConnectionSettings BindSettings(Type settingsType)
    {
        if (NormalizeOptional(config.GetValue<string?>("workspace")) is not null &&
            settingsType.GetProperty("Workspace")?.PropertyType != typeof(string))
            throw new InvalidOperationException($"workspace is not supported by connection '{Id}'.");
        return (ConnectionSettings)config.Bind(settingsType, "id", "name", "integration", "limits");
    }
    public virtual ConnectionLimitsOptions Limits => new(config.GetMemberSection());

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class ConnectionLimitsOptions(Configuration config)
{
    public virtual int MaxParallel => checked((int)(config.GetMemberValue<uint?>() ?? 1));
    public virtual int MinInterval => checked((int)(config.GetMemberValue<uint?>() ?? 0));
}
