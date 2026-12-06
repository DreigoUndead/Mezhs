namespace Mezhs.Configuration;

public static class YamlConfig
{
    private const string OverrideComment = "# Add personal overrides for the adjacent base configuration here.\n";

    public static Configuration LoadOverridableYaml(ConfigSource source)
    {
        var root = Read(source.Path);
        if (!source.Overridable)
            return root;

        // Remove legacy full-copy configuration after the override migration.
        File.Delete(PersonalPath(source.Path, "local"));
        var overridePath = PersonalPath(source.Path, "override");
        EnsureOverride(overridePath);
        if (!ContainsValues(overridePath))
            return root;
        return root.Merge(Read(overridePath));
    }

    private static string PersonalPath(string path, string qualifier) => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(path))!,
        $"{Path.GetFileNameWithoutExtension(path)}.{qualifier}{Path.GetExtension(path)}");

    private static void EnsureOverride(string path)
    {
        if (File.Exists(path))
            return;
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(file);
            writer.Write(OverrideComment);
        }
        catch (IOException) when (File.Exists(path)) { /* Concurrent first startup. */ }
    }

    private static Configuration Read(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("MEŽS configuration file was not found.", path);
        try
        {
            return new Configuration(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is InvalidOperationException or YamlDotNet.Core.YamlException)
        {
            throw new InvalidOperationException($"Invalid configuration '{path}': {ex.Message}", ex);
        }
    }

    public static string ResolvePath(ConfigSource source, string path) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source.Path))!, path));

    private static bool ContainsValues(string path) =>
        File.ReadLines(path).Any(line =>
            !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'));

}
