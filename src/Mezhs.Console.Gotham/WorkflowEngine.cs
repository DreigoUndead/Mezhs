using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using YamlDotNet.Serialization;

namespace Mezhs.Console.Gotham;

internal sealed class WorkflowEngine(WorkflowState state, Action<InstructionResult> record,
    Action<string, string, string> export)
{
    private readonly StringBuilder _output = new();

    private ProcedureFrame Frame => state.Frames[^1];
    private InstructionBlock Block => Frame.Blocks[^1];

    public static WorkflowState Bootstrap(string project, bool interactive = false, string? entryPoint = "init.yaml")
    {
        var path = Path.Combine(AppContext.BaseDirectory, "init.yaml");
        var frame = WorkflowFiles.Parse(path, File.ReadAllText(path));
        frame.Variables["project"] = [project];
        if (entryPoint is not null)
            frame.Variables["entryPoint"] = [WorkflowFiles.NormalizeEntryPoint(entryPoint)];
        frame.Variables["gothamConsole"] = ["true"];
        if (interactive)
        {
            var overrides = Path.Combine(project, ".gotham", "workflow");
            frame.Variables["projectWorkflowRoot"] =
                [Directory.Exists(overrides) ? WorkflowFiles.ValidateProjectWorkflowRoot(overrides) : ""];
        }
        return new WorkflowState { Frames = [frame] };
    }

    public string Start(bool interactive = false)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "gotham.yaml");
        var configuration = new DeserializerBuilder().Build()
            .Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
        _output.AppendLine(configuration[interactive ? "InteractiveStartPrompt" : "StartPrompt"].TrimEnd());
        return Advance();
    }

    public string Respond(string response, string? result)
    {
        var pending = state.Pending
            ?? throw new InvalidOperationException("No instruction is awaiting a response.");
        if (pending.Variable is { } variable)
        {
            if (string.IsNullOrWhiteSpace(response) || response == "#undefined")
                throw new ArgumentException("Provide a valid value.");

            Set(state.Frames[0], variable, [response]);
            if (LookupOptional(variable) is ["#undefined"])
                Set(Frame, variable, [response]);
            record(new InstructionResult(Frame.Source, "Set", pending.Prompt, "Complete", response));
            state.Pending = null;
            return Advance();
        }

        var instruction = CurrentInstruction();
        string outcome = response;
        if (pending.Options.Length != 0)
        {
            if (!int.TryParse(response, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number < 1 || number > pending.Options.Length)
                throw new ArgumentException("Select one of the displayed option numbers.");
            outcome = pending.Options[number - 1];
        }

        state.Pending = null;
        instruction.Action.Respond(this, instruction, pending.Prompt, outcome, result);
        return Advance();
    }

    private string Advance()
    {
        while (!state.Ended && state.Frames.Count != 0 && state.Pending is null)
        {
            if (Block.Index >= Block.Instructions.Count)
            {
                Frame.Blocks.RemoveAt(Frame.Blocks.Count - 1);
                if (Frame.Blocks.Count == 0)
                    Return(null);
                continue;
            }

            var instruction = CurrentInstruction();
            try
            {
                instruction.Action.Execute(this, instruction);
            }
            catch (MissingVariableException ex)
            {
                Pause($"{ex.Message} Provide a valid value. Inspect the workflow repository if unclear.", []);
                state.Pending!.Variable = ex.Variable;
            }
        }

        if (state.Pending is null)
        {
            state.Ended = true;
            _output.AppendLine("Execution ended.");
        }

        return state.LastOutput = _output.ToString().TrimEnd();
    }

    internal void Call(ProcedureFrame frame) => state.Frames.Add(frame);

    internal void Return(string[]? value)
    {
        var source = Frame.Source;
        state.Frames.RemoveAt(state.Frames.Count - 1);
        if (state.Frames.Count == 0)
            return;

        var instruction = CurrentInstruction();
        instruction.Action.OnReturn(this, instruction, source, value);
    }

    internal void Loop()
    {
        if (Frame.Blocks.Count < 2)
            throw new InvalidOperationException("Loop requires an enclosing instruction.");
        Frame.Blocks.RemoveAt(Frame.Blocks.Count - 1);
        Block.Index--;
    }

    internal void End()
    {
        state.Frames.Clear();
        state.Ended = true;
    }

    internal void Print(string text) => _output.AppendLine(text);

    internal void Export(string path, string heading, string details) => export(path, heading, details);

    internal void Pause(string prompt, string[] options, bool requiresResult = false)
    {
        state.Pending = new PendingInstruction
        {
            Prompt = prompt, Options = options, RequiresResult = requiresResult
        };
        Print(prompt);
        for (var i = 0; i < options.Length; i++)
            Print($"{i + 1} - {options[i]}");
    }

    internal void Complete(Instruction instruction, string prompt, string outcome, string? result)
    {
        Record(instruction, prompt, outcome, result);
        Block.Index++;
        var handler = FindHandler(instruction, outcome);
        if (handler is not null)
            Frame.Blocks.Add(new InstructionBlock { Instructions = handler });
    }

    private JsonArray? FindHandler(Instruction instruction, string outcome)
    {
        if (instruction.Data[outcome] is JsonArray local)
            return local;
        for (var i = state.Frames.Count - 1; i >= 0; i--)
            if (state.Frames[i].Global[instruction.Action.Name] is JsonObject handlers &&
                handlers["Any"] is JsonObject results &&
                results[outcome] is JsonArray global)
                return global;
        return null;
    }

    internal void Record(Instruction instruction, string prompt, string outcome, string? result) =>
        record(new InstructionResult(Frame.Source, instruction.Action.Name, prompt, outcome, result));

    internal string Expand(string text) => WorkflowFiles.Substitute(text, Lookup);

    internal void Set(string name, string[] value) => Set(Frame, name, value);

    private void Set(ProcedureFrame frame, string name, string[] value)
    {
        frame = state.Frames.FirstOrDefault(candidate =>
            candidate.Global["Variables"] is JsonArray variables &&
            variables.Any(variable => Instruction.Text(variable) == name)) ?? frame;

        if (name is "workflowRoot" or "projectWorkflowRoot")
        {
            if (value.Length != 1)
                throw new ArgumentException($"{name} requires one path or URL.");
            value = [name == "workflowRoot"
                ? WorkflowFiles.ValidateWorkflowRoot(value[0])
                : WorkflowFiles.ValidateProjectWorkflowRoot(value[0])];
        }
        if (name == "entryPoint")
            value = [WorkflowFiles.NormalizeEntryPoint(value.Single())];
        frame.Variables[name] = value;
    }

    internal string[] Lookup(string name)
    {
        var value = LookupOptional(name);
        if (value is ["#undefined"])
            throw new MissingVariableException(name);
        return value;
    }

    internal string[] LookupOptional(string name)
    {
        for (var i = state.Frames.Count - 1; i >= 0; i--)
            if (state.Frames[i].Variables.TryGetValue(name, out var value))
                return value;
        return ["#undefined"];
    }

    private Instruction CurrentInstruction() =>
        Instruction.Parse(Block.Instructions[Block.Index]);
}

internal sealed class MissingVariableException(string name)
    : Exception($"Workflow variable \"{name}\" is not set.")
{
    public string Variable { get; } = name;
}
