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
                if (!File.Exists(fullPath))
                    continue;
                return (fullPath, File.ReadAllText(fullPath));
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        throw new FileNotFoundException($"No matching file for '{pattern}'.");
    }

    public static bool Exists(string pattern, Func<string, string[]> lookup)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            throw new ArgumentException("Exists requires a local path.");
        foreach (var path in Expand(pattern, lookup))
        {
            if (IsHttp(path, out _) || path.Contains("#undefined", StringComparison.Ordinal))
                throw new ArgumentException("Exists requires a resolved local path.");
            try
            {
                _ = File.GetAttributes(Path.GetFullPath(path));
                return true;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return false;
    }

    internal static string NormalizeEntryPoint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "init.yaml";

        var path = value.Trim().Replace('\\', '/');
        if (path.Split('/').Any(part => part.Length == 0 || part == "." || part == "..")
            || path.IndexOfAny([':', '?', '#', '[', ']', '%']) >= 0
            || !path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The entry point must be a relative workflow .yaml path.");

        return path;
    }

    internal static string ValidateWorkflowRoot(string value) =>
        ValidateRoot(value, required: true, root =>
        {
            if (IsHttp(root, out var uri))
                _ = GithubDirectoryUri(uri, "environments");

            Read("[root]/workflow/init.yaml", _ => [root]);
            Read("[root]/workflow/global.yaml", _ => [root]);
        });

    internal static string ValidateProjectWorkflowRoot(string value) =>
        ValidateRoot(value, required: false, root =>
        {
            if (IsHttp(root, out var uri))
            {
                if (uri.Host == "raw.githubusercontent.com")
                    ValidateGithubDirectory(uri);
                else
                {
                    using var response = Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead)
                        .GetAwaiter().GetResult();
                    response.EnsureSuccessStatusCode();
                }
            }
            else
            {
                // Enumeration verifies access even when the directory is empty.
                using var entries = Directory.EnumerateFileSystemEntries(root).GetEnumerator();
                entries.MoveNext();
            }
        });

    private static string ValidateRoot(string value, bool required, Action<string> validate)
    {
        var root = value.Trim();
        if (root.Length == 0)
        {
            if (required)
                throw new ArgumentException("The Gotham repository root is required.");
            return "";
        }

        try
        {
            if (IsHttp(root, out var uri))
            {
                if (uri.Query.Length != 0 || uri.Fragment.Length != 0)
                    throw new ArgumentException("Use a root URL without a query or fragment.");
                root = NormalizeGithubRoot(uri).AbsoluteUri.TrimEnd('/');
            }
            else
                root = Path.GetFullPath(root);

            validate(root);
            return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or HttpRequestException or OperationCanceledException or ArgumentException or NotSupportedException)
        {
            throw new ArgumentException($"Cannot access workflow root '{root}': {ex.Message}", ex);
        }
    }

    internal static Uri NormalizeGithubRoot(Uri root)
    {
        if (root.Host != "github.com")
            return root;

        var parts = root.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4 || parts[2] != "tree")
            throw new ArgumentException("Use a GitHub tree URL including the branch, tag or commit.");

        return new Uri("https://raw.githubusercontent.com/"
            + string.Join("/", parts.Take(2).Concat(parts.Skip(3))));
    }

    private static bool IsHttp(string path, out Uri uri)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var parsed)
            && (parsed.Scheme == "http" || parsed.Scheme == "https"))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private static void ValidateGithubDirectory(Uri root)
    {
        // Raw GitHub directory URLs do not support GET. Try the possible
        // revision/path boundaries using the contents API (refs may contain /).
        foreach (var uri in GithubDirectoryCandidates(root))
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Mezhs-Gotham");
            using var response = Http.SendAsync(request).GetAwaiter().GetResult();
            if (response.StatusCode == HttpStatusCode.NotFound)
                continue;
            response.EnsureSuccessStatusCode();
            if (JsonNode.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()) is JsonArray)
                return;
        }
        throw new DirectoryNotFoundException("The GitHub workflow directory was not found.");
    }

    internal static IEnumerable<Uri> GithubDirectoryCandidates(Uri root)
    {
        var parts = root.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var revisionStart = parts.Length >= 4 && parts[2] == "refs"
            && (parts[3] == "heads" || parts[3] == "tags") ? 4 : 2;
        for (var end = parts.Length; end > revisionStart; end--)
        {
            var revisionRoot = new Uri(root.GetLeftPart(UriPartial.Authority) + "/"
                + string.Join("/", parts.Take(end)));
            var directory = string.Join("/", parts.Skip(end).Select(Uri.UnescapeDataString));
            yield return GithubDirectoryUri(revisionRoot, directory);
        }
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
        root = NormalizeGithubRoot(root);
        if (root.Host != "raw.githubusercontent.com")
            throw new NotSupportedException("HTTP directory listing requires a GitHub repository root.");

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
        foreach (var value in lookup(match.Groups[1].Value).Where(value => value.Length != 0))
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
