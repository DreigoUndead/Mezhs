using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;

namespace Mezhs.Configuration;

public sealed class Configuration
{
    private YamlMappingNode Root { get; }

    public Configuration(string yaml) : this(Parse(yaml)) { }
    private Configuration(YamlMappingNode root) => Root = root;

    public T? GetValue<T>(params string[] keys) => GetValue(typeof(T), keys) is { } value ? (T)value : default;

    private object? GetValue(Type type, params string[] keys)
    {
        var node = FindNode(keys);
        if (node is null)
            return default;

        var yaml = Serialize(node);
        var deserializer = new DeserializerBuilder().Build();
        if (node is YamlScalarNode scalar)
        {
            var value = deserializer.Deserialize<object>(yaml);
            if (value is null)
                return default;

            var targetType = Nullable.GetUnderlyingType(type) ?? type;
            if (targetType == typeof(string))
                return scalar.Value;
            if (targetType == typeof(object) || targetType.IsInstanceOfType(value))
                return value;
            if (!targetType.IsEnum && typeof(IConvertible).IsAssignableFrom(targetType))
                return Convert.ChangeType(scalar.Value, targetType, CultureInfo.InvariantCulture);
        }

        return deserializer.Deserialize(yaml, type);
    }

    public object Bind(Type type, params string[] excludedKeys)
    {
        var instance = Activator.CreateInstance(type) ?? throw new InvalidOperationException($"Cannot construct configuration type {type.Name}.");
        foreach (var property in type.GetProperties().Where(p => p.SetMethod is { IsPublic: true, IsStatic: false } && p.GetIndexParameters().Length == 0))
        {
            var key = MemberKey(property.Name);
            if (excludedKeys.Contains(key, StringComparer.Ordinal) || !Contains(key)) continue;
            var value = GetValue(property.PropertyType, key);
            if (value is null) continue;
            if (value is string raw) value = raw.Trim();
            property.SetValue(instance, value is string text && text.Length == 0 ? null : value);
        }
        return instance;
    }

    public static string MemberKey(string name) =>
        char.ToLowerInvariant(name[0]) + name[1..];

    public T? GetMemberValue<T>([CallerMemberName] string name = "") =>
        GetValue<T>(MemberKey(name));

    public Configuration GetMemberSection([CallerMemberName] string name = "") =>
        GetSection(MemberKey(name)) ?? new Configuration(new YamlMappingNode());

    public bool Contains(params string[] keys) => FindNode(keys) is not null;

    public Configuration? GetSection(params string[] keys)
    {
        var node = FindNode(keys);
        return node is null || node is YamlScalarNode && GetValue<object?>(keys) is null
            ? null : new Configuration(node as YamlMappingNode
            ?? throw new InvalidOperationException($"{string.Join(".", keys)} must be a YAML mapping."));
    }

    public IReadOnlyList<Configuration> GetSections(params string[] keys)
    {
        var node = FindNode(keys);
        if (node is null || node is YamlScalarNode && GetValue<object?>(keys) is null)
            return [];
        if (node is not YamlSequenceNode sequence)
            throw new InvalidOperationException($"{string.Join(".", keys)} must be a YAML sequence.");
        return Array.AsReadOnly(sequence.Children.Select(item => new Configuration(item as YamlMappingNode
            ?? throw new InvalidOperationException("Expected a mapping in configuration sequence."))).ToArray());
    }

    public IReadOnlyDictionary<string, Configuration> GetMapping(params string[] keys)
    {
        var section = GetSection(keys) ?? new Configuration(new YamlMappingNode());
        return new ReadOnlyDictionary<string, Configuration>(section.Root.Children.ToDictionary(
            entry => (entry.Key as YamlScalarNode)?.Value ?? throw new InvalidOperationException("Expected a scalar mapping key."),
            entry => new Configuration(entry.Value as YamlMappingNode ?? throw new InvalidOperationException("Expected a YAML mapping.")),
            StringComparer.Ordinal));
    }

    public Configuration Merge(Configuration overlay)
    {
        var result = (YamlMappingNode)Clone(Root);
        Merge(result, (YamlMappingNode)Clone(overlay.Root));
        return new Configuration(result);
    }

    public Configuration WithSection(string key, Configuration section)
    {
        var result = (YamlMappingNode)Clone(Root);
        result.Children[new YamlScalarNode(key)] = Clone(section.Root);
        return new Configuration(result);
    }

    public Configuration WithValue(string key, string value)
    {
        var result = (YamlMappingNode)Clone(Root);
        result.Children[new YamlScalarNode(key)] = new YamlScalarNode(value) { Style = YamlDotNet.Core.ScalarStyle.DoubleQuoted };
        return new Configuration(result);
    }

    private YamlNode? FindNode(params string[] keys)
    {
        YamlNode node = Root;
        foreach (var key in keys)
        {
            if (node is not YamlMappingNode mapping)
                throw new InvalidOperationException($"Cannot read '{key}' from a non-mapping configuration section.");
            if (!mapping.Children.TryGetValue(new YamlScalarNode(key), out var child))
                return null;
            node = child;
        }
        return node;
    }

    private static YamlMappingNode Parse(string yaml)
    {
        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        stream.Load(reader);
        return stream.Documents.Count == 1 && stream.Documents[0].RootNode is YamlMappingNode root
            ? root : throw new InvalidOperationException("Configuration must contain one YAML mapping document.");
    }

    private static YamlNode Clone(YamlNode node) => node switch
    {
        YamlScalarNode scalar => new YamlScalarNode(scalar.Value) { Tag = scalar.Tag, Style = scalar.Style },
        YamlSequenceNode sequence => new YamlSequenceNode(sequence.Children.Select(Clone)) { Tag = sequence.Tag, Style = sequence.Style },
        YamlMappingNode mapping => new YamlMappingNode(mapping.Children.Select(entry => new KeyValuePair<YamlNode, YamlNode>(Clone(entry.Key), Clone(entry.Value)))) { Tag = mapping.Tag, Style = mapping.Style },
        _ => throw new InvalidOperationException("Unsupported YAML node.")
    };

    private static void Merge(YamlMappingNode target, YamlMappingNode overlay)
    {
        foreach (var entry in overlay.Children)
        {
            if (target.Children.TryGetValue(entry.Key, out var current))
                target.Children[entry.Key] = Merge(current, entry.Value);
            else
                target.Add(entry.Key, entry.Value);
        }
    }

    private static YamlNode Merge(YamlNode target, YamlNode overlay)
    {
        if (target is YamlMappingNode targetMap && overlay is YamlMappingNode overlayMap)
        {
            Merge(targetMap, overlayMap);
            return targetMap;
        }
        if (target is YamlSequenceNode targetSequence && overlay is YamlSequenceNode overlaySequence &&
            TryIndexById(targetSequence, out var targetById) && TryIndexById(overlaySequence, out _))
        {
            foreach (var item in overlaySequence.Children.Cast<YamlMappingNode>())
            {
                var id = Id(item);
                if (targetById.TryGetValue(id, out var existing))
                    Merge(existing, item);
                else
                    targetSequence.Add(item);
            }
            return targetSequence;
        }
        return overlay;
    }

    private static bool TryIndexById(
        YamlSequenceNode sequence, out Dictionary<string, YamlMappingNode> items)
    {
        items = new(StringComparer.OrdinalIgnoreCase);
        foreach (var item in sequence.Children)
        {
            if (item is not YamlMappingNode map || Id(map) is not { Length: > 0 } id ||
                !items.TryAdd(id, map))
                return false;
        }
        return items.Count > 0;
    }

    private static string Id(YamlMappingNode map) =>
        map.Children.TryGetValue(new YamlScalarNode("id"), out var node) && node is YamlScalarNode id
            ? id.Value ?? string.Empty
            : string.Empty;

    private static string Serialize(YamlNode node)
    {
        var yaml = new YamlStream(new YamlDocument(node));
        var buffer = new StringBuilder();
        using var writer = new StringWriter(buffer, CultureInfo.InvariantCulture);
        yaml.Save(writer, assignAnchors: false);
        return buffer.ToString();
    }
}
