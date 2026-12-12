using System.Text.Json.Nodes;

namespace Mezhs.Console.Gotham;

internal sealed record Instruction(string Action, JsonObject Data)
{
    private static readonly HashSet<string> Actions = new(StringComparer.Ordinal)
    {
        "Ask", "Do", "Set", "If", "Execute", "Return", "End", "Loop", "Read", "Print", "Global"
    };

    public static Instruction Parse(JsonNode? node)
    {
        var data = node switch
        {
            JsonObject mapping => mapping,
            JsonValue scalar => new JsonObject { [Text(scalar)] = null },
            _ => throw new FormatException("An instruction must be a mapping or action name.")
        };
        var names = data.Select(pair => pair.Key).Where(Actions.Contains).ToArray();
        // Set is an assignment target of Ask, Do, Execute and Read as well as a standalone action.
        if (names.Contains("Ask") || names.Contains("Do") || names.Contains("Execute") || names.Contains("Read"))
            names = names.Where(name => name != "Set").ToArray();
        if (names.Length != 1)
            throw new FormatException("Each instruction must contain exactly one action.");
        var instruction = new Instruction(names[0], data);
        instruction.Validate();
        return instruction;
    }

    public string Value => Data[Action] is null ? "" : Text(Data[Action]);
    public string? Property(string name) => Data[name] is { } value ? Text(value) : null;
    public bool Flag(string name) => Property(name) switch
    {
        null or "false" or "False" => false,
        "true" or "True" => true,
        _ => throw new FormatException($"{name} must be true or false.")
    };
    public static string Text(JsonNode? node) =>
        node is JsonValue scalar && scalar.TryGetValue<string>(out var value)
            ? value : throw new FormatException("Expected a scalar value.");
    public static string[] Values(JsonNode node) =>
        node is JsonArray array ? array.Select(Text).ToArray() : [Text(node)];

    public string[] Options => Data["Options"] is { } options ? Values(options) :
        Action == "Do" ? ["Complete", "Fail"] :
        Action == "Ask" && !Data.ContainsKey("Set") ? ["Yes", "No", "Unknown"] : [];

    private void Validate()
    {
        if (Action == "Global")
        {
            if (Data.Count != 1 || Data[Action] is not JsonArray declarations)
                throw new FormatException("Global requires a list of declarations.");
            foreach (var node in declarations)
            {
                var declaration = Parse(node);
                if (declaration.Action == "Set" ||
                    declaration.Action == "Ask" && declaration.Data.ContainsKey("Set"))
                    continue;
                if (declaration.Value != "Any" ||
                    !declaration.Data.Any(pair => pair.Key != declaration.Action && pair.Value is JsonArray))
                    throw new FormatException("Global requires Set, Ask with Set, or an action Any handler.");
            }
            return;
        }

        if (Action is not ("End" or "Loop" or "Return") && string.IsNullOrWhiteSpace(Value))
            throw new FormatException($"{Action} requires a value.");
        var properties = Action switch
        {
            "Ask" => new[] { "Set", "Options", "Default", "Validate", "Nullable" },
            "Do" => new[] { "Options", "Set", "Validate", "Nullable" },
            "Set" => new[] { "Value", "Validate", "Nullable", "From", "Exclude", "Format" },
            "Execute" => new[] { "Arguments", "Set", "Validate", "Nullable" },
            "Read" => new[] { "Set" },
            _ => Array.Empty<string>()
        };
        foreach (var pair in Data)
        {
            if (pair.Key == Action || properties.Contains(pair.Key))
                continue;
            if (pair.Value is not JsonArray block)
                throw new FormatException($"Unsupported {Action} property '{pair.Key}'.");
            ValidateList(block);
        }
        if (Action == "Set" && (Data.ContainsKey("From") || Data.ContainsKey("Exclude") || Data.ContainsKey("Format")))
        {
            if (Property("From") != "Globals" || Property("Format") != "Arguments" || Data.ContainsKey("Value"))
                throw new FormatException("Set From Globals requires Format: Arguments and no Value.");
            if (Data["Exclude"] is { } excludes)
                _ = Values(excludes);
        }
        if (Data.ContainsKey("Validate") && Property("Validate") is not ("ValidLocalDir" or "ValidGitLocalDir"))
            throw new FormatException($"Unknown validator '{Property("Validate")}'.");
        if (Data.ContainsKey("Nullable"))
            _ = Flag("Nullable");
        if (Data.ContainsKey("Options"))
        {
            var options = Options;
            if (options.Length == 0 || options.Distinct(StringComparer.Ordinal).Count() != options.Length)
                throw new FormatException("Options must contain distinct values.");
        }
    }

    public static void ValidateList(JsonArray list)
    {
        foreach (var item in list)
            _ = Parse(item);
    }
}
