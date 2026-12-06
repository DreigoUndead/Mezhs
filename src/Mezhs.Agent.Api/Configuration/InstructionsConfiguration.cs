using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Mezhs.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Configuration;

public static class InstructionsConfiguration
{
    private static Config Configuration { get; set; } = null!;
    private static string SourcePath { get; set; } = null!;

    public static void Initialize(ConfigSource agentSource)
    {
        var path = YamlConfig.ResolvePath(agentSource, "instructions.yaml");
        Configuration = ReadWithFileContext(path, () => File.Exists(path) ? YamlConfig.LoadOverridableYaml(new ConfigSource(path, agentSource.Overridable)) : new Config("{}"));
        SourcePath = path;
    }

    public static IReadOnlyDictionary<string, string> Texts => ReadWithFileContext(SourcePath, ReadTexts);

    private static T ReadWithFileContext<T>(string path, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not IOException and not UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Invalid instructions file '{path}': {ex.Message}", ex);
        }
    }

    private static IReadOnlyDictionary<string, string> ReadTexts()
    {
        var values = Configuration.GetMemberValue<Dictionary<string, string?>?>(nameof(Texts)) ?? new();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, value) in values)
        {
            if (!Regex.IsMatch(id, "^[a-z][a-z0-9_-]*$", RegexOptions.CultureInvariant))
                throw new InvalidOperationException("Instruction text IDs must be lowercase alphanumeric names (with _ or -).");
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"Instruction text '{id}' must have a nonempty text value.");
            result.Add(id, value.Trim());
        }
        return new ReadOnlyDictionary<string, string>(result);
    }
}
