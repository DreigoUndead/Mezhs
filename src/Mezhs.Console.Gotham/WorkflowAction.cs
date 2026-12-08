using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mezhs.Console.Gotham;

internal sealed record Instruction(WorkflowAction Action, JsonObject Data)
{
    private static readonly WorkflowAction[] Actions =
    [
        new PromptAction("Do", ["Complete", "Fail"], requireResult: true),
        new PromptAction("Ask", ["Yes", "No", "Other"]),
        new SetAction(), new IfAction(), new LoopAction(), new ReadAction(),
        new ExecuteAction(), new ReturnAction(), new EndAction(), new PrintAction(), new ExportAction()
    ];

    public string Value => Text(Data[Action.Name]);

    public static Instruction Parse(JsonNode? node)
    {
        var data = node switch
        {
            JsonObject mapping => mapping,
            JsonValue scalar => new JsonObject { [Text(scalar)] = "" },
            _ => throw new FormatException("Invalid instruction.")
        };

        var candidates = Actions.Where(action => data.ContainsKey(action.Name)).ToArray();
        var action = candidates.SingleOrDefault(candidate =>
            candidates.All(other => other == candidate || candidate.Properties.Contains(other.Name)))
            ?? throw new FormatException("Each instruction must contain exactly one action.");
        return new Instruction(action, data);
    }

    public static string Text(JsonNode? node) =>
        node is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text
            : throw new FormatException("Expected a scalar instruction value.");

    public static string[] Values(JsonNode node) =>
        node is JsonArray array ? array.Select(Text).ToArray() : [Text(node)];

    public string[] Options(WorkflowEngine engine, string[] defaults) =>
        Data["Options"] switch
        {
            null => defaults,
            JsonObject source => WorkflowFiles.DirectoryNames(
                engine.Expand(Text(source["Root"])),
                engine.Expand(Text(source["Directories"])))
                .Concat(source["Append"] is JsonNode append ? Values(append) : [])
                .Distinct(StringComparer.Ordinal).ToArray(),
            var options => Values(options)
        };
}

internal abstract class WorkflowAction(string name)
{
    public string Name { get; } = name;
    public virtual string[] Properties => [];

    public abstract void Execute(WorkflowEngine engine, Instruction instruction);

    public virtual void Respond(WorkflowEngine engine, Instruction instruction, string prompt,
        string outcome, string? result) =>
        throw new InvalidOperationException($"{Name} does not accept a response.");

    public virtual void OnReturn(WorkflowEngine engine, Instruction instruction, string source,
        string[]? value) =>
        throw new InvalidOperationException($"{Name} does not invoke a procedure.");
}

internal sealed class PromptAction(string name, string[] defaults, bool requireResult = false)
    : WorkflowAction(name)
{
    public override void Execute(WorkflowEngine engine, Instruction instruction) =>
        engine.Pause(engine.Expand(instruction.Value), instruction.Options(engine, defaults), requireResult);

    public override void Respond(WorkflowEngine engine, Instruction instruction, string prompt,
        string outcome, string? result)
    {
        if (requireResult && string.IsNullOrWhiteSpace(result))
            throw new ArgumentException($"A {Name} response requires a result description.");
        engine.Complete(instruction, prompt, outcome, result);
    }
}

internal sealed class SetAction() : WorkflowAction("Set")
{
    private static readonly Regex Arithmetic = new(@"^\s*(\[[^\[\]]+\]|[+-]?[0-9]+)\s+([+-])\s+(\[[^\[\]]+\]|[+-]?[0-9]+)\s*$");

    private static string Evaluate(WorkflowEngine engine, string value)
    {
        var match = Arithmetic.Match(value);
        if (!match.Success)
            return engine.Expand(value);
        if (!int.TryParse(engine.Expand(match.Groups[1].Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var left)
            || !int.TryParse(engine.Expand(match.Groups[3].Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var right))
            throw new ArgumentException($"Invalid integer operands in '{value}'.");
        return (match.Groups[2].Value == "+" ? checked(left + right) : checked(left - right))
            .ToString(CultureInfo.InvariantCulture);
    }

    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        if (instruction.Data["Value"] is JsonNode assigned)
        {
            var values = assigned is JsonArray
                ? Instruction.Values(assigned).Select(engine.Expand).ToArray()
                : [Evaluate(engine, Instruction.Text(assigned))];
            engine.Set(instruction.Value, values);
            engine.Complete(instruction, instruction.Value, "Complete", string.Join(", ", values));
            return;
        }

        engine.Pause(engine.Expand(Instruction.Text(instruction.Data["Question"])),
            instruction.Options(engine, []));
    }

    public override void Respond(WorkflowEngine engine, Instruction instruction, string prompt,
        string outcome, string? result)
    {
        engine.Set(instruction.Value, [outcome]);
        engine.Complete(instruction, prompt, outcome, result);
    }
}

internal sealed class IfAction() : WorkflowAction("If")
{
    private static readonly Regex Comparison = new(@"^\s*(.+?)\s*(!=|=)\s*(.*?)\s*$");

    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        var value = instruction.Value;
        if (value.StartsWith("Exists(", StringComparison.Ordinal) && value.EndsWith(')'))
        {
            var exists = WorkflowFiles.Exists(value[7..^1], engine.Lookup);
            engine.Complete(instruction, engine.Expand(value), exists ? "Yes" : "No", exists ? "true" : "false");
            return;
        }
        var match = Comparison.Match(value);
        if (!match.Success)
            throw new FormatException($"Invalid comparison '{value}'.");
        var left = match.Groups[1].Value.Trim();
        var expected = engine.Expand(match.Groups[3].Value);
        Func<string, string[]> lookup = expected == "#undefined" ? engine.LookupOptional : engine.Lookup;
        var actual = left.StartsWith('[') ? WorkflowFiles.Substitute(left, lookup) : string.Join(", ", lookup(left));
        var equal = string.Equals(actual, expected, StringComparison.Ordinal);
        var passed = match.Groups[2].Value == "=" ? equal : !equal;
        engine.Complete(instruction, WorkflowFiles.Substitute(value, lookup), passed ? "Yes" : "No", actual);
    }
}

internal sealed class PrintAction() : WorkflowAction("Print")
{
    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        var text = engine.Expand(instruction.Value);
        engine.Print(text);
        engine.Complete(instruction, text, "Complete", null);
    }
}

internal sealed class ExportAction() : WorkflowAction("Export")
{
    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        var path = Path.GetFullPath(engine.Expand(instruction.Value));
        var heading = engine.Expand(instruction.Data["Heading"] is JsonNode headingNode
            ? Instruction.Text(headingNode) : "Workflow results");
        var details = engine.Expand(instruction.Data["Details"] is JsonNode detailsNode
            ? Instruction.Text(detailsNode) : "");
        engine.Export(path, heading, details);
        engine.Print($"Exported workflow results to {path}.");
        engine.Complete(instruction, path, "Complete", null);
    }
}

internal sealed class ReadAction() : WorkflowAction("Read")
{
    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        var file = WorkflowFiles.Read(instruction.Value, engine.Lookup);
        engine.Print($"--- {file.Path} ---");
        engine.Print(file.Content);
        engine.Complete(instruction, engine.Expand(instruction.Value), "Complete", file.Path);
    }
}

internal sealed class ExecuteAction() : WorkflowAction("Execute")
{
    public override string[] Properties => ["Set"];

    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        var prompt = engine.Expand(instruction.Value);
        var arguments = instruction.Data["Arguments"] is JsonNode node
            ? Instruction.Values(node).Select(engine.Expand).ToArray()
            : [];
        if (prompt.EndsWith(".sh", StringComparison.OrdinalIgnoreCase))
        {
            ScriptResult result;
            try
            {
                var script = WorkflowFiles.Read(instruction.Value, engine.Lookup);
                result = WorkflowScript.Run(script.Content, arguments);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or HttpRequestException or OperationCanceledException)
            {
                result = new ScriptResult(null, "", ex.Message);
            }

            engine.Print(result.Evidence);
            if (result.Success && instruction.Data["Set"] is JsonNode target)
                engine.Set(Instruction.Text(target), [result.Output.TrimEnd('\r', '\n')]);
            engine.Complete(instruction, prompt, result.Success ? "Complete" : "Fail", result.Evidence);
            return;
        }

        var file = WorkflowFiles.Read(instruction.Value, engine.Lookup);
        var child = WorkflowFiles.Parse(file.Path, file.Content);
        child.Variables["arguments"] = arguments.Length == 0 ? ["#undefined"] : arguments;
        engine.Call(child);
    }

    public override void OnReturn(WorkflowEngine engine, Instruction instruction, string source,
        string[]? value)
    {
        if (instruction.Data["Set"] is JsonNode target && value is not null)
            engine.Set(Instruction.Text(target), value);
        engine.Complete(instruction, engine.Expand(instruction.Value), "Complete",
            value is null ? source : string.Join(", ", value));
    }
}

internal sealed class LoopAction() : WorkflowAction("Loop")
{
    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        engine.Record(instruction, engine.Expand(instruction.Value), "Complete", null);
        engine.Loop();
    }
}

internal sealed class ReturnAction() : WorkflowAction("Return")
{
    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        var value = instruction.Value;
        var returned = string.IsNullOrEmpty(value) ? null : engine.Lookup(value);
        engine.Record(instruction, engine.Expand(value), "Complete",
            returned is null ? null : string.Join(", ", returned));
        engine.Return(returned);
    }
}

internal sealed class EndAction() : WorkflowAction("End")
{
    public override void Execute(WorkflowEngine engine, Instruction instruction)
    {
        engine.Record(instruction, engine.Expand(instruction.Value), "Complete", null);
        engine.End();
    }
}
