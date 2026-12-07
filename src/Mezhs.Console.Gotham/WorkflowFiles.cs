using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Mezhs.Console.Gotham;

internal static class WorkflowFiles
{
    private static readonly HttpClient Http = new();
    private static readonly Regex Placeholder = new(@"\[([^\[\]]+)\]");

    public static string Substitute(string text, Func<string, string[]> lookup) =>
        Placeholder.Replace(text, match => string.Join(", ", lookup(match.Groups[1].Value)));

    public static (string Path, string Content) Read(string pattern, Func<string, string[]> lookup)
    {
        foreach (var path in Expand(pattern, lookup))
        {
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) &&
                (uri.Scheme == "http" || uri.Scheme == "https"))
            {
                using var response = Http.GetAsync(uri).GetAwaiter().GetResult();
                if (response.StatusCode == HttpStatusCode.NotFound)
                    continue;
                response.EnsureSuccessStatusCode();
                return (path, response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }

            try
            {
                var fullPath = Path.GetFullPath(path);
                return (fullPath, File.ReadAllText(fullPath));
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        throw new FileNotFoundException($"No matching file for '{pattern}'.");
    }

    private static IEnumerable<string> Expand(string pattern, Func<string, string[]> lookup)
    {
        var match = Placeholder.Match(pattern);
        if (!match.Success)
        {
            yield return pattern;
            yield break;
        }

        // Expand only placeholders in the original path, not in replacement values.
        foreach (var value in lookup(match.Groups[1].Value))
            foreach (var tail in Expand(pattern[(match.Index + match.Length)..], lookup))
                yield return pattern[..match.Index] + value + tail;
    }

    public static ProcedureFrame Parse(string source, string content)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(content));
        if (stream.Documents.Count != 1)
            throw new FormatException($"Expected one YAML document in '{source}'.");

        var root = ConvertNode(stream.Documents[0].RootNode);
        var frame = new ProcedureFrame { Source = source };
        var instructions = root switch
        {
            JsonArray sequence => sequence,
            JsonObject mapping => mapping["Instructions"] as JsonArray
                ?? throw new FormatException($"Missing Instructions in '{source}'."),
            _ => throw new FormatException($"Invalid procedure in '{source}'.")
        };
        if (root is JsonObject document && document["Global"] is JsonNode global)
            frame.Global = (JsonObject)global;
        frame.Blocks.Add(new InstructionBlock { Instructions = instructions });
        return frame;
    }

    private static JsonNode ConvertNode(YamlNode node) => node switch
    {
        YamlScalarNode scalar => JsonValue.Create(scalar.Value ?? "")!,
        YamlSequenceNode sequence => new JsonArray(sequence.Children.Select(ConvertNode).ToArray()),
        YamlMappingNode mapping => new JsonObject(mapping.Children.Select(pair =>
            new KeyValuePair<string, JsonNode?>(
                (pair.Key as YamlScalarNode)?.Value
                    ?? throw new FormatException("YAML keys must be scalar."),
                ConvertNode(pair.Value)))),
        _ => throw new FormatException($"Unsupported YAML node: {node.NodeType}.")
    };
}
