using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Mezhs.Agent.Policy;
using Mezhs.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Configuration;

public static class AgentOptions
{
    private static Config Config { get; set; } = null!;
    private static ConfigSource Source { get; set; } = null!;

    public static void Initialize(ConfigSource source)
    {
        source = source with { Path = Path.GetFullPath(source.Path) };
        Config = YamlConfig.LoadOverridableYaml(source);
        Source = source;
    }

    public static string AgentStorage => YamlConfig.ResolvePath(Source, Config.GetMemberValue<string?>() ?? "data/agent.sqlite");
    public static DirectoryInfo Workspace
    {
        get
        {
            var directory = new DirectoryInfo(YamlConfig.ResolvePath(Source, Config.GetMemberValue<string?>() ?? "."));
            directory.Create();
            return directory;
        }
    }
    public static IReadOnlyDictionary<string, PolicySettings> Policies
    {
        get
        {
            var messageKey = Mezhs.Configuration.Configuration.MemberKey(nameof(PolicySettings.Messages));
            var messages = Config.GetMemberSection(nameof(PolicySettings.Messages));
            var policies = Config.GetMapping(Mezhs.Configuration.Configuration.MemberKey(nameof(Policies))).ToDictionary(
                entry => ReadPolicyId(entry.Key),
                entry => new PolicySettings(entry.Value.WithSection(messageKey,
                    messages.Merge(entry.Value.GetMemberSection(nameof(PolicySettings.Messages)))), entry.Key.Trim()),
                StringComparer.OrdinalIgnoreCase);
            return new ReadOnlyDictionary<string, PolicySettings>(policies);
        }
    }

    public static class Server
    {
        public static string Listen => Config.GetMemberSection(nameof(Server)).GetMemberValue<string?>() ?? "http://127.0.0.1:5060";
    }

    private static string ReadPolicyId(string key) =>
        key.Trim() is { Length: > 0 } id ? id : throw new InvalidOperationException("Agent policy id cannot be empty.");
}

public class AgentRuntimeMessages(Config config)
{
    public virtual string Continue => Required();
    public virtual string PolicyCorrection => Required();
    public virtual string CommandCorrection => Required();
    public virtual string CommandResults => Required();
    public virtual string ProtocolIntro => Required();
    public virtual string ShellContext => Required();
    public virtual string Initial => Required();
    public virtual string PolicyInstructions => Required();
    public virtual string TruncationNotice => Required();
    public virtual string CompletionGuidance => Required();

    private string Required([CallerMemberName] string name = "") =>
        config.GetMemberValue<string?>(name) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException($"messages.{Mezhs.Configuration.Configuration.MemberKey(name)} is required.");
}
