using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Mezhs.Console.Gotham;

internal static class WorkflowFiles
{
    private static readonly HttpClient Http = new();
    private static readonly Regex Placeholder = new(@"\[([^\[\]]+)\]");

    public static string Substitute(string text, Func<string, string[]?> lookup) =>
        Placeholder.Replace(text, match => lookup(match.Groups[1].Value) is { } values
            ? string.Join(", ", values) : "null");

    // A standalone reference retains its list (or null); embedded references
    // expand in list order for assignments and reverse order for file lookup.
    public static string[]? Values(string value, Func<string, string[]?> lookup)
    {
        var match = Placeholder.Match(value);
        if (match.Success && match.Index == 0 && match.Length == value.Length)
            return lookup(match.Groups[1].Value)?.ToArray();
        return Expand(value, lookup, false).ToArray();
    }

    private static IEnumerable<string> Expand(string pattern, Func<string, string[]?> lookup, bool reverse)
    {
        var match = Placeholder.Match(pattern);
        if (!match.Success)
        {
            yield return pattern;
            yield break;
        }
        var values = lookup(match.Groups[1].Value) ?? [];
        IEnumerable<string> ordered = reverse ? values.Reverse() : values;
        foreach (var value in ordered)
        {
            if (reverse && value.Length == 0)
                continue;
            foreach (var tail in Expand(pattern[(match.Index + match.Length)..], lookup, reverse))
                yield return pattern[..match.Index] + value + tail;
        }
    }

    public static string Resolve(string path, string? source)
    {
        if (IsHttp(path, out var uri))
            return NormalizeGithubRoot(uri).AbsoluteUri;
        if (Path.IsPathFullyQualified(path))
            return Path.GetFullPath(path);
        if (source is not null && IsHttp(source, out var parent))
            return new Uri(parent, path.Replace('\\', '/')).AbsoluteUri;
        var directory = source is null ? Environment.CurrentDirectory :
            Path.GetDirectoryName(Path.GetFullPath(source))!;
        return Path.GetFullPath(path, directory);
    }

    public static (string Path, string Content) Read(string pattern, Func<string, string[]?> lookup,
        string? source = null)
    {
        foreach (var candidate in Expand(pattern, lookup, true))
        {
            var path = Resolve(candidate, source);
            if (IsHttp(path, out var uri))
            {
                using var response = Http.GetAsync(uri).GetAwaiter().GetResult();
                if (response.StatusCode == HttpStatusCode.NotFound)
                    continue;
                response.EnsureSuccessStatusCode();
                return (path, response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
            try { return (path, File.ReadAllText(path)); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        throw new FileNotFoundException($"No matching file for '{pattern}'.");
    }

    public static bool Exists(string pattern, Func<string, string[]?> lookup, string? source = null)
    {
        foreach (var candidate in Expand(pattern, lookup, true))
        {
            var path = Resolve(candidate, source);
            if (IsHttp(path, out var uri))
            {
                using var response = Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead)
                    .GetAwaiter().GetResult();
                if (response.StatusCode == HttpStatusCode.NotFound)
                    continue;
                response.EnsureSuccessStatusCode();
                return true;
            }
            try { _ = File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return false;
    }

    internal static string[] Validate(string validator, string[] values)
    {
        if (values.Length != 1 || string.IsNullOrWhiteSpace(values[0]))
            throw new ArgumentException($"{validator} requires one directory.");
        var value = values[0];
        if (validator == "ValidGitLocalDir" && IsHttp(value, out var remote))
        {
            if (remote.Query.Length != 0 || remote.Fragment.Length != 0)
                throw new ArgumentException("Use a directory URL without a query or fragment.");
            var raw = NormalizeGithubRoot(remote);
            if (raw.Host != "raw.githubusercontent.com")
                throw new ArgumentException("Use a GitHub tree or raw GitHub directory URL.");
            ValidateGithubDirectory(raw);
            return [raw.AbsoluteUri.TrimEnd('/')];
        }
        if (validator is not ("ValidLocalDir" or "ValidGitLocalDir"))
            throw new ArgumentException($"Unknown validator '{validator}'.");
        if (IsHttp(value, out _) || !Path.IsPathFullyQualified(value))
            throw new ArgumentException("An absolute local directory path is required.");
        var path = Path.GetFullPath(value);
        using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
        entries.MoveNext();
        return [path];
    }

    internal static Uri NormalizeGithubRoot(Uri root)
    {
        if (root.Host != "github.com")
            return root;
        var parts = root.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4 || parts[2] is not ("tree" or "blob"))
            throw new ArgumentException("Use a GitHub tree or blob URL including a branch, tag or commit.");
        return new Uri("https://raw.githubusercontent.com/" +
            string.Join("/", parts.Take(2).Concat(parts.Skip(3))));
    }

    private static bool IsHttp(string path, out Uri uri)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var parsed) &&
            (parsed.Scheme is "http" or "https"))
        {
            uri = parsed;
            return true;
        }
        uri = null!;
        return false;
    }

    private static void ValidateGithubDirectory(Uri root)
    {
        // GitHub raw URLs have no directory listing. Try revision/path boundaries
        // through the contents API, including refs which contain a slash.
        var parts = root.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.UnescapeDataString).ToArray();
        var start = parts.Length >= 4 && parts[2] == "refs" &&
            (parts[3] is "heads" or "tags") ? 4 : 2;
        for (var end = start + 1; end <= parts.Length; end++)
        {
            var revision = string.Join("/", parts.Skip(start).Take(end - start));
            var directory = string.Join("/", parts.Skip(end).Select(Uri.EscapeDataString));
            var uri = $"https://api.github.com/repos/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}/contents/{directory}?ref={Uri.EscapeDataString(revision)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Gotham");
            using var response = Http.SendAsync(request).GetAwaiter().GetResult();
            if (response.StatusCode == HttpStatusCode.NotFound)
                continue;
            response.EnsureSuccessStatusCode();
            if (JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()) is JsonArray)
                return;
        }
        throw new DirectoryNotFoundException("The GitHub directory was not found.");
    }

    public static ProcedureFrame Load(string pattern, Func<string, string[]?> lookup, string? source = null)
    {
        var file = Read(pattern, lookup, source);
        if (!file.Path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) &&
            !file.Path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Execute requires a YAML file.");
        return Parse(file.Path, file.Content);
    }

    public static ProcedureFrame Parse(string source, string content)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(content));
        if (stream.Documents.Count != 1 ||
            ConvertNode(stream.Documents[0].RootNode) is not JsonArray instructions)
            throw new FormatException($"Expected one YAML instruction list in '{source}'.");
        Instruction.ValidateList(instructions);
        return new ProcedureFrame
        {
            Source = source,
            Blocks = [new InstructionBlock { Instructions = instructions }]
        };
    }

    private static JsonNode? ConvertNode(YamlNode node) => node switch
    {
        YamlScalarNode scalar when (scalar.Style is ScalarStyle.Plain or ScalarStyle.Any) &&
            (scalar.Value is null or "" or "~" ||
             string.Equals(scalar.Value, "null", StringComparison.OrdinalIgnoreCase)) => null,
        YamlScalarNode scalar => JsonValue.Create(scalar.Value ?? ""),
        YamlSequenceNode sequence => new JsonArray(sequence.Children.Select(ConvertNode).ToArray()),
        YamlMappingNode mapping => new JsonObject(mapping.Children.Select(pair =>
            new KeyValuePair<string, JsonNode?>((pair.Key as YamlScalarNode)?.Value
                ?? throw new FormatException("YAML keys must be scalar."), ConvertNode(pair.Value)))),
        _ => throw new FormatException($"Unsupported YAML node: {node.NodeType}.")
    };
}
