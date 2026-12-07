using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mezhs.Console.Gotham;

internal sealed class WorkflowEngine(WorkflowState state, Action<InstructionResult> record)
{
    private static readonly string[] Actions = ["Do", "Ask", "Set", "If", "Loop", "Read", "Execute", "Return", "End"];
    private static readonly Regex Comparison = new(@"^\s*(.+?)\s*(!=|=)\s*(.*?)\s*$");
    private readonly StringBuilder _output = new();

    private ProcedureFrame Frame => state.Frames[^1];
    private InstructionBlock Block => Frame.Blocks[^1];

    public static WorkflowState Bootstrap(string project)
    {
        // Only the entry questions and initial path construction belong to the host.
        // Task classification and subsequent role transitions are consumed by YAML.
        var frame = WorkflowFiles.Parse("<Start>", """
            - Set: taskType
              Question: What type of task is this?
              Options: [New change, Assigned role, Bug fix, Research, Other]
            - Set: workflowRoot
              Question: What is the URL or physical address to the Gotham repository root? For a URL, use the raw content URL including the workflow branch.
            - Set: projectWorkflowRoot
              Question: What is the URL or physical address to the project workflow root (the project override directory)?
            - Set: environment
              Question: What is your environment?
              Options: [mezhs, codex, other]
            - Set: workflow
              Value:
                - "[projectWorkflowRoot]"
                - "[workflowRoot]/environments/[environment]/workflow"
                - "[workflowRoot]/workflow"
            - Execute: "[workflow]/init.yaml"
            """);
        frame.Variables["project"] = [project];
        return new WorkflowState { Frames = [frame] };
    }

    public string Start()
    {
        _output.AppendLine("""
            Execute the instruction presented by Gotham. Do not select or invent workflow steps.
            For questions with options, call Gotham.exe Response with the option number.
            For a requested value without options, call Response with the value.
            For Do, also provide a result description as the second argument.
            Example: Gotham.exe Response "1" "Implemented the approved change."
            """);
        return Advance();
    }

    public string Respond(string response, string? result)
    {
        if (state.Pending is not { } pending)
            throw new InvalidOperationException("No instruction is awaiting a response.");

        var instruction = CurrentInstruction();
        string outcome = response;
        if (pending.Options.Length != 0)
        {
            if (!int.TryParse(response, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number < 1 || number > pending.Options.Length)
                throw new ArgumentException("Select one of the displayed option numbers.");
            outcome = pending.Options[number - 1];
        }
        if (pending.Action == "Do" && string.IsNullOrWhiteSpace(result))
            throw new ArgumentException("A Do response requires a result description.");

        if (pending.Action == "Set")
            Frame.Variables[Text(instruction["Set"])] = [outcome];

        state.Pending = null;
        Complete(instruction, pending.Action, pending.Prompt, outcome, result);
        return Advance();
    }

    private string Advance()
    {
        while (!state.Ended && state.Frames.Count != 0)
        {
            if (Block.Index >= Block.Instructions.Count)
            {
                Frame.Blocks.RemoveAt(Frame.Blocks.Count - 1);
                if (Frame.Blocks.Count == 0)
                    Return(null);
                continue;
            }

            var instruction = CurrentInstruction();
            var action = ActionName(instruction);
            var value = Text(instruction[action]);
            var prompt = Expand(value);
            switch (action)
            {
                case "Do":
                case "Ask":
                    return Pause(action, prompt, Options(instruction,
                        action == "Do" ? ["Complete", "Fail"] : ["Yes", "No", "Other"]));
                case "Set":
                    if (instruction["Value"] is JsonNode assigned)
                    {
                        var values = Values(assigned).Select(Expand).ToArray();
                        Frame.Variables[value] = values;
                        Complete(instruction, action, value, "Complete", string.Join(", ", values));
                    }
                    else
                    {
                        return Pause(action, Expand(Text(instruction["Question"])), Options(instruction, []));
                    }
                    break;
                case "If":
                    var match = Comparison.Match(value);
                    if (!match.Success)
                        throw new FormatException($"Invalid comparison '{value}'.");
                    var left = match.Groups[1].Value.Trim();
                    var actual = left.StartsWith('[') ? Expand(left) : string.Join(", ", Lookup(left));
                    var expected = Expand(match.Groups[3].Value);
                    var equal = string.Equals(actual, expected, StringComparison.Ordinal);
                    var passed = match.Groups[2].Value == "=" ? equal : !equal;
                    Complete(instruction, action, prompt, passed ? "Yes" : "No", actual);
                    break;
                case "Read":
                    var read = WorkflowFiles.Read(value, Lookup);
                    _output.AppendLine($"--- {read.Path} ---").AppendLine(read.Content);
                    Complete(instruction, action, prompt, "Complete", read.Path);
                    break;
                case "Execute":
                    var file = WorkflowFiles.Read(value, Lookup);
                    var child = WorkflowFiles.Parse(file.Path, file.Content);
                    if (instruction["Arguments"] is JsonNode arguments)
                        child.Variables["arguments"] = [Expand(Text(arguments))];
                    state.Frames.Add(child);
                    break;
                case "Loop":
                    if (Frame.Blocks.Count < 2)
                        throw new InvalidOperationException("Loop requires an enclosing instruction.");
                    Record(action, prompt, "Complete", null);
                    Frame.Blocks.RemoveAt(Frame.Blocks.Count - 1);
                    Block.Index--;
                    break;
                case "Return":
                    var returned = string.IsNullOrEmpty(value) ? null : Lookup(value);
                    Record(action, prompt, "Complete", returned is null ? null : string.Join(", ", returned));
                    Return(returned);
                    break;
                case "End":
                    Record(action, prompt, "Complete", null);
                    state.Frames.Clear();
                    state.Ended = true;
                    break;
            }
        }

        state.Ended = true;
        _output.AppendLine("Execution ended.");
        return SaveOutput();
    }

    private void Return(string[]? value)
    {
        var source = Frame.Source;
        state.Frames.RemoveAt(state.Frames.Count - 1);
        if (state.Frames.Count == 0)
            return;

        // The caller remains at Execute until the invoked procedure returns.
        var instruction = CurrentInstruction();
        if (instruction["Set"] is JsonNode target && value is not null)
            Frame.Variables[Text(target)] = value;
        Complete(instruction, "Execute", Expand(Text(instruction["Execute"])),
            "Complete", value is null ? source : string.Join(", ", value));
    }

    private string Pause(string action, string prompt, string[] options)
    {
        state.Pending = new PendingInstruction { Action = action, Prompt = prompt, Options = options };
        _output.AppendLine(prompt);
        for (var i = 0; i < options.Length; i++)
            _output.AppendLine($"{i + 1} - {options[i]}");
        return SaveOutput();
    }

    private string SaveOutput() => state.LastOutput = _output.ToString().TrimEnd();

    private void Complete(JsonObject instruction, string action, string prompt, string outcome, string? result)
    {
        Record(action, prompt, outcome, result);
        Block.Index++;
        var handler = FindHandler(instruction, action, outcome);
        if (handler is not null)
            Frame.Blocks.Add(new InstructionBlock { Instructions = handler });
    }

    private JsonArray? FindHandler(JsonObject instruction, string action, string outcome)
    {
        if (instruction[outcome] is JsonArray local)
            return local;
        for (var i = state.Frames.Count - 1; i >= 0; i--)
            if (state.Frames[i].Global[action] is JsonObject handlers &&
                handlers["Any"] is JsonObject results &&
                results[outcome] is JsonArray global)
                return global;
        return null;
    }

    private void Record(string action, string instruction, string outcome, string? result) =>
        record(new InstructionResult(Frame.Source, action, instruction, outcome, result));

    private string Expand(string text) => WorkflowFiles.Substitute(text, Lookup);

    private string[] Lookup(string name)
    {
        for (var i = state.Frames.Count - 1; i >= 0; i--)
            if (state.Frames[i].Variables.TryGetValue(name, out var value))
                return value;
        return ["#undefined"];
    }

    private JsonObject CurrentInstruction()
    {
        var node = Block.Instructions[Block.Index];
        return node switch
        {
            JsonObject mapping => mapping,
            JsonValue scalar => new JsonObject { [Text(scalar)] = "" },
            _ => throw new FormatException($"Invalid instruction in '{Frame.Source}'.")
        };
    }

    private static string ActionName(JsonObject instruction)
    {
        // Execute may have a Set property for its return target.
        var matches = Actions.Where(instruction.ContainsKey)
            .Where(action => action != "Set" || !instruction.ContainsKey("Execute")).ToArray();
        if (matches.Length != 1)
            throw new FormatException("Each instruction must contain exactly one action.");
        return matches[0];
    }

    private static string Text(JsonNode? node) =>
        node is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text
            : throw new FormatException("Expected a scalar instruction value.");

    private static string[] Values(JsonNode node) =>
        node is JsonArray array ? array.Select(Text).ToArray() : [Text(node)];

    private static string[] Options(JsonObject instruction, string[] defaults) =>
        instruction["Options"] is JsonNode options ? Values(options) : defaults;
}
