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

    public static string[] DirectoryNames(string root, string directory)
    {
        IEnumerable<string> names;
        if (Uri.TryCreate(root, UriKind.Absolute, out var uri) &&
            (uri.Scheme == "http" || uri.Scheme == "https"))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, GithubDirectoryUri(uri, directory));
            request.Headers.UserAgent.ParseAdd("Mezhs-Gotham");
            using var response = Http.SendAsync(request).GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            var content = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            names = ParseDirectoryNames(content);
        }
        else
        {
            names = Directory.EnumerateDirectories(Path.Combine(root, directory))
                .Select(path => Path.GetFileName(path));
        }

        return names.OrderBy(name => name, StringComparer.Ordinal).ToArray();
    }

    internal static string[] ParseDirectoryNames(string content) =>
        JsonNode.Parse(content)!.AsArray()
            .Where(item => item?["type"]?.GetValue<string>() == "dir")
            .Select(item => item!["name"]!.GetValue<string>()).ToArray();

    internal static Uri GithubDirectoryUri(Uri root, string directory)
    {
        if (root.Host != "raw.githubusercontent.com")
            throw new NotSupportedException("HTTP directory listing requires a raw GitHub repository root.");

        var parts = root.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString).ToArray();
        if (parts.Length < 3)
            throw new ArgumentException("The raw GitHub repository root must include a branch, tag or commit.");

        var revision = string.Join("/", parts.Skip(2));
        if (revision.StartsWith("refs/heads/", StringComparison.Ordinal))
            revision = revision["refs/heads/".Length..];
        else if (revision.StartsWith("refs/tags/", StringComparison.Ordinal))
            revision = revision["refs/tags/".Length..];

        var path = string.Join("/", directory.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));
        return new Uri($"https://api.github.com/repos/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}/contents/{path}?ref={Uri.EscapeDataString(revision)}");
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
