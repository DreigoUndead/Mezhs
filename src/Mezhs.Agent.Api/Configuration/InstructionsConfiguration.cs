using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Mezhs.Configuration;
using Config = Mezhs.Configuration.Configuration;

namespace Mezhs.Agent.Configuration;

public static class InstructionsConfiguration
{
    private static Config? _config;

    public static void Initialize(ConfigSource agentSource)
    {
        var path = YamlConfig.ResolvePath(agentSource, "instructions.yaml");
        try
        {
            var candidate = File.Exists(path) ? YamlConfig.LoadOverridableYaml(new ConfigSource(path, agentSource.Overridable)) : new Config("texts: {}");
            _ = ReadTexts(candidate);
            _config = candidate;
        }
        catch (Exception ex) when (ex is not IOException and not UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Invalid instructions file '{path}': {ex.Message}", ex);
        }
    }

    public static IReadOnlyDictionary<string, string> Texts => ReadTexts(_config ?? throw new InvalidOperationException("Instructions configuration has not been initialized."));

    private static IReadOnlyDictionary<string, string> ReadTexts(Config candidate)
    {
        _ = candidate.GetSection("texts") ?? throw new InvalidOperationException("Expected a single YAML document with a 'texts' mapping.");
        var values = candidate.GetValue<Dictionary<string, string?>>("texts") ?? throw new InvalidOperationException("Instruction texts are required.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, value) in values)
        {
            if (!Regex.IsMatch(id, "^[a-z][a-z0-9_-]*$", RegexOptions.CultureInvariant))
                throw new InvalidOperationException("Instruction text IDs must be lowercase alphanumeric names (with _ or -).");
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"Instruction text '{id}' must have a nonempty text value.");
            if (!result.TryAdd(id, value.Trim()))
                throw new InvalidOperationException($"Duplicate instruction text '{id}'.");
        }
        return new ReadOnlyDictionary<string, string>(result);
    }
}
