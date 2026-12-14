using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mezhs.Console.Gotham;

internal sealed class WorkflowEngine(WorkflowState state,
    Action<InstructionResult> record, Action<WorkflowState> checkpoint)
{
    private readonly StringBuilder _output = new();
    private static readonly Regex Arithmetic = new(@"^\s*(\[[^\[\]]+\]|[+-]?[0-9]+)\s+([+-])\s+(\[[^\[\]]+\]|[+-]?[0-9]+)\s*$");
    private static readonly Regex Comparison = new(@"^\s*(.+?)\s*(!=|=)\s*(.*?)\s*$");

    private ProcedureFrame Frame => state.Frames[^1];
    private InstructionBlock Block => Frame.Blocks[^1];
    private string Source => Block.Source ?? Frame.Source;
    private Instruction Current => Instruction.Parse(Block.Instructions[Block.Index]);

    public static WorkflowState StartState(string filePath, string[]? arguments = null)
    {
        var state = new WorkflowState
        {
            Frames = [WorkflowFiles.Load(filePath, name => throw new MissingVariableException(name))]
        };
        foreach (var argument in arguments ?? [])
        {
            if (argument is null)
                throw new ArgumentException("Startup arguments must be strings.");
            var separator = argument.IndexOf('=');
            var name = separator >= 0 ? argument[..separator] :
                argument.EndsWith("[]", StringComparison.Ordinal) ? argument[..^2] : argument;
            if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$") || name == "arguments")
                throw new ArgumentException("Invalid startup variable name.");
            if (separator < 0)
            {
                if (state.Globals.ContainsKey(name))
                    throw new ArgumentException($"Duplicate null or empty-list variable '{name}'.");
                state.Globals[name] = new Variable(true, argument.EndsWith("[]", StringComparison.Ordinal) ? [] : null);
                continue;
            }
            var value = argument[(separator + 1)..];
            if (state.Globals.TryGetValue(name, out var previous) && previous.Value is not { Length: > 0 })
                throw new ArgumentException($"Cannot mix null or empty-list and scalar values for '{name}'.");
            state.Globals[name] = new Variable(true, [.. (previous?.Value ?? []), value]);
        }
        if (global::Mezhs.Console.MezhsExecutionContext.IsAvailable)
            state.Globals["environment"] = new Variable(true, ["mezhs"]);
        return state;
    }

    public string Start()
    {
        Print("Execute the presented instruction. Use Resume to redisplay it. " +
            "Select an option number or provide the requested value. For Do include a result description.");
        return Advance();
    }

    public string Execute(string filePath)
    {
        if (state.Ended || state.Frames.Count == 0 || state.Pending is null)
            throw new InvalidOperationException("Execute requires an active workflow awaiting a response.");
        var child = WorkflowFiles.Load(filePath, Lookup, Source);
        child.External = true;
        child.Variables["arguments"] = new Variable(true, null);
        child.Suspended = state.Pending;
        state.Pending = null;
        state.Frames.Add(child);
        record(new InstructionResult(child.Source, "Execute", filePath, "Entered", null));
        return Advance();
    }

    public string Restore()
    {
        state.Ended = false;
        state.Pending = null;
        Print("Workflow state restored. External actions have not been undone.");
        if (Current.Action is "Ask" or "Do")
        {
            try { Present(Current); }
            catch (MissingVariableException ex) { RequestVariable(ex.Variable); }
            catch (Exception ex) { PauseRetry(ex.Message); }
        }
        else
            Pause(new PendingInstruction
            {
                Kind = "Continue",
                Prompt = $"Restored instruction: {Current.Action} {DisplayValue(Current)}",
                Options = ["Continue"]
            });
        return Finish();
    }

    public string Respond(string? response, string? result)
    {
        var pending = state.Pending ?? throw new InvalidOperationException("No instruction is awaiting a response.");
        var selected = Select(pending, response);
        if (pending.Kind is "Retry" or "Continue")
        {
            state.Pending = null;
            Block.RetryPrompt = null;
            if (pending.Kind == "Retry" && selected == "Ignore")
            {
                var ignored = Current;
                Record(ignored, DisplayValue(ignored), "Ignored", pending.Prompt);
                Block.Index++;
            }
            return Advance(skipCheckpoint: pending.Kind == "Continue");
        }
        if (pending.Kind == "Variable")
        {
            var name = pending.Variable!;
            var definition = FindVariable(name) ?? new Variable();
            var value = Input(selected, definition.Nullable, definition.Validator);
            AssignMissing(name, definition with { Assigned = true, Value = value });
            record(new InstructionResult(Source, "Set", name, "Complete", Display(value)));
            state.Pending = null;
            return Advance(skipCheckpoint: true);
        }

        var instruction = Current;
        if (pending.RequiresResult && string.IsNullOrWhiteSpace(result))
            throw new ArgumentException("A Do response requires a result description.");
        if (instruction.Action == "Ask" && instruction.Property("Set") is { } nameToSet)
            Assign(nameToSet, Input(selected, instruction.Flag("Nullable"), instruction.Property("Validate")));
        if (instruction.Action == "Do" && selected == "Complete" && instruction.Property("Set") is { } resultTarget)
            Assign(resultTarget, Input(result, instruction.Flag("Nullable"), instruction.Property("Validate")));
        state.Pending = null;
        Complete(instruction, pending.Prompt, selected ?? "null", result);
        return Advance();
    }

    private static string? Select(PendingInstruction pending, string? response)
    {
        if (response == "" && pending.Default is not null)
            return pending.Default;
        if (pending.Options.Length == 0)
            return response;
        if (!int.TryParse(response, NumberStyles.None, CultureInfo.InvariantCulture, out var choice) ||
            choice < 1 || choice > pending.Options.Length)
            throw new ArgumentException("Select one of the displayed option numbers.");
        return pending.Options[choice - 1];
    }

    private string Advance(bool skipCheckpoint = false)
    {
        while (!state.Ended && state.Frames.Count != 0 && state.Pending is null)
        {
            if (Block.Index >= Block.Instructions.Count)
            {
                if (Frame.Blocks.Count == 1)
                    Return(false, null);
                else
                    Frame.Blocks.RemoveAt(Frame.Blocks.Count - 1);
                continue;
            }
            if (Block.RetryPrompt is { } failure)
            {
                PauseRetry(failure);
                break;
            }
            if (!skipCheckpoint)
            {
                state.Position++;
                checkpoint(state);
            }
            skipCheckpoint = false;
            var instruction = Current;
            try
            {
                Run(instruction);
            }
            catch (MissingVariableException ex)
            {
                RequestVariable(ex.Variable);
            }
            catch (Exception ex)
            {
                // A failed automatic instruction remains at the same cursor.
                // Execute failures can run one inherited recovery handler before
                // offering an explicit retry. Other errors are input/runtime errors.
                Record(instruction, DisplayValue(instruction), "Fail", ex.Message);
                if (instruction.Action == "Execute")
                {
                    Block.RetryPrompt = ex.Message;
                    if (PushHandler(instruction, "Fail", false))
                    {
                        Print($"ERROR: {ex.Message}");
                        continue;
                    }
                }
                PauseRetry(ex.Message);
            }
        }
        if (state.Pending is null && (state.Ended || state.Frames.Count == 0))
        {
            state.Ended = true;
            Print("Execution ended.");
        }
        return Finish();
    }

    private void Run(Instruction instruction)
    {
        switch (instruction.Action)
        {
            case "Ask":
            case "Do":
                Present(instruction);
                break;
            case "Set":
            {
                var name = instruction.Value;
                if (instruction.Property("From") == "Globals")
                    Assign(name, [FormatGlobals(instruction)]);
                else if (!instruction.Data.ContainsKey("Value"))
                    DeclareLocal(name);
                else
                {
                    var value = Evaluate(instruction.Data["Value"]);
                    Assign(name, Validate(value, instruction.Property("Validate"), true));
                }
                Complete(instruction, name, "Complete", instruction.Data.ContainsKey("Value") || instruction.Data.ContainsKey("From") ? Display(Lookup(name)) : null);
                break;
            }
            case "Global":
                Register(instruction.Data["Global"]!.AsArray());
                Complete(instruction, "Global", "Complete", null);
                break;
            case "If":
            {
                var passed = Condition(instruction.Value);
                Complete(instruction, instruction.Value, passed ? "Yes" : "No", passed.ToString());
                break;
            }
            case "Print":
            {
                var text = Expand(instruction.Value);
                Print(text);
                Complete(instruction, text, "Complete", null);
                break;
            }
            case "Read":
            {
                var file = WorkflowFiles.Read(instruction.Value, Lookup, Source);
                if (instruction.Property("Set") is { } target)
                    Assign(target, [file.Content.Trim()]);
                else
                {
                    var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(file.Content)));
                    if (!state.ReadHashes.TryGetValue(file.Path, out var previous) || previous != hash)
                    {
                        Print($"--- {file.Path} ---");
                        Print(file.Content);
                        state.ReadHashes[file.Path] = hash;
                    }
                }
                Complete(instruction, instruction.Value, "Complete", file.Path);
                break;
            }
            case "Execute":
            {
                var child = WorkflowFiles.Load(instruction.Value, Lookup, Source);
                var arguments = instruction.Data["Arguments"] is { } node ? Evaluate(node) : null;
                child.Variables["arguments"] = new Variable(true, arguments);
                state.Frames.Add(child);
                break;
            }
            case "Return":
            {
                var hasValue = instruction.Value.Length != 0;
                var value = hasValue ? Lookup(instruction.Value) : null;
                Return(hasValue, value, instruction);
                break;
            }
            case "Loop":
                if (Frame.Blocks.Count < 2)
                    throw new InvalidOperationException("Loop requires an enclosing outcome block.");
                Record(instruction, "Loop", "Complete", null);
                var advanced = Block.ParentAdvanced;
                Frame.Blocks.RemoveAt(Frame.Blocks.Count - 1);
                if (advanced)
                    Block.Index--;
                Block.RetryPrompt = null;
                break;
            case "End":
                Record(instruction, "End", "Complete", null);
                state.Frames.Clear();
                state.Ended = true;
                break;
            default:
                throw new FormatException($"Unsupported action '{instruction.Action}'.");
        }
    }

    private void Present(Instruction instruction) => Pause(new PendingInstruction
    {
        Prompt = Expand(instruction.Value),
        Options = instruction.Options.Select(Expand).ToArray(),
        RequiresResult = instruction.Action == "Do",
        Default = instruction.Property("Default") is { } value ? Expand(value) : null
    });

    private void RequestVariable(string name)
    {
        var definition = FindVariable(name);
        Pause(new PendingInstruction
        {
            Kind = "Variable",
            Variable = name,
            Prompt = definition?.Question is { } prompt ? Expand(prompt) :
                $"Set value for workflow variable {name}",
            Options = definition?.Options?.Select(Expand).ToArray() ?? [],
            Default = definition?.Default is { } value ? Expand(value) : null
        });
    }

    private void PauseRetry(string error) => Pause(new PendingInstruction
    {
        Kind = "Retry",
        Prompt = $"ERROR: {error}\nResolve the error and retry, or ignore {Current.Action} {DisplayValue(Current)}.",
        Options = ["Retry", "Ignore"]
    });

    private void Pause(PendingInstruction pending)
    {
        state.Pending = pending;
        Show(pending);
    }

    private void Show(PendingInstruction pending)
    {
        Print(pending.Prompt);
        if (pending.Default is not null)
            Print($"Default: {pending.Default}");
        for (var i = 0; i < pending.Options.Length; i++)
            Print($"{i + 1} - {pending.Options[i]}");

        if (pending.RequiresResult)
            Print("Respond using: Response <number> \"<result description>\"");
    }

    private void Return(bool hasValue, string[]? value, Instruction? instruction = null)
    {
        var child = Frame;
        // Validate the target before removing the child, so an invalid return
        // cannot leave the call stack half-popped.
        Instruction? caller = null;
        string[]? checkedValue = value;
        if (!child.External && state.Frames.Count > 1)
        {
            var parentBlock = state.Frames[^2].Blocks[^1];
            caller = Instruction.Parse(parentBlock.Instructions[parentBlock.Index]);
            if (hasValue && caller.Property("Set") is not null)
                checkedValue = Validate(value, caller.Property("Validate"), caller.Flag("Nullable") || caller.Property("Validate") is null);
        }
        if (instruction is not null)
            Record(instruction, instruction.Value, "Complete", hasValue ? Display(value) : null);
        state.Frames.RemoveAt(state.Frames.Count - 1);
        if (state.Frames.Count == 0)
            return;
        if (child.External)
        {
            state.Pending = child.Suspended;
            if (state.Pending is not null)
                Show(state.Pending);
            return;
        }
        if (caller is null || caller.Action != "Execute")
            throw new InvalidOperationException("The parent instruction is not an Execute.");
        if (hasValue && caller.Property("Set") is { } target)
            Assign(target, checkedValue);
        Complete(caller, caller.Value, "Complete", hasValue ? Display(value) : child.Source);
    }

    private void Complete(Instruction instruction, string prompt, string outcome, string? result)
    {
        Record(instruction, prompt, outcome, result);
        var advanced = outcome != "Fail";
        if (advanced)
            Block.Index++;
        PushHandler(instruction, outcome, advanced);
    }

    private bool PushHandler(Instruction instruction, string outcome, bool advanced)
    {
        JsonArray? instructions = null;
        string? id = null;
        var source = Source;
        if (instruction.Data[outcome] is JsonArray local)
        {
            instructions = local;
            id = $"{Frame.Id}:local:{Source}:{Block.Index - (advanced ? 1 : 0)}:{instruction.Action}:{outcome}";
        }
        else
        {
            var key = instruction.Action + ":" + outcome;
            if (state.GlobalHandlers.TryGetValue(key, out var handler))
            {
                instructions = handler.Instructions;
                source = handler.Source;
                id = "global:" + key;
            }
        }
        if (instructions is null || id is null)
            return false;
        if (state.Frames.SelectMany(frame => frame.Blocks).Any(block => block.HandlerId == id))
        {
            Print("Recovery handler is already active. Resolve the current failure without recursive escalation.");
            return false;
        }
        Frame.Blocks.Add(new InstructionBlock
        {
            Instructions = instructions,
            Source = source,
            HandlerId = id,
            ParentAdvanced = advanced
        });
        return true;
    }

    private void Register(JsonArray definitions)
    {
        foreach (var node in definitions)
        {
            var definition = Instruction.Parse(node);
            if (definition.Action == "Set" || definition.Action == "Ask" && definition.Property("Set") is not null)
            {
                var name = definition.Action == "Set" ? definition.Value : definition.Property("Set")!;
                var old = FindVariable(name) ?? new Variable();
                var registered = old with
                {
                    Question = definition.Action == "Ask" ? definition.Value : old.Question,
                    Validator = definition.Property("Validate") ?? old.Validator,
                    Nullable = definition.Data.ContainsKey("Nullable") ? definition.Flag("Nullable") : old.Nullable,
                    Options = definition.Action == "Ask" ? definition.Options : old.Options,
                    Default = definition.Property("Default") ?? old.Default
                };
                if (definition.Data.ContainsKey("Value"))
                    registered = registered with { Assigned = true,
                        Value = Validate(Evaluate(definition.Data["Value"]), registered.Validator,
                            definition.Action == "Set" || registered.Nullable) };
                else if (registered.Assigned)
                {
                    var value = Validate(registered.Value, registered.Validator,
                        registered.Nullable || registered.Validator is null && registered.Question is null);
                    if (registered.Options is { Length: > 0 } options &&
                        (value is not { Length: 1 } || !options.Contains(value[0], StringComparer.Ordinal)))
                        throw new ArgumentException($"Invalid value for workflow variable '{name}'.");
                    registered = registered with { Value = value };
                }
                state.Globals[name] = registered;
                continue;
            }
            foreach (var pair in definition.Data)
                if (pair.Key != definition.Action && pair.Value is JsonArray handler)
                    state.GlobalHandlers[definition.Action + ":" + pair.Key] = new GlobalHandler(Source, handler);
        }
    }

    private string FormatGlobals(Instruction instruction)
    {
        var excluded = instruction.Data["Exclude"] is { } node
            ? Instruction.Values(node).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        excluded.Add(instruction.Value);
        return string.Join(" ", state.Globals.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Where(pair => pair.Value.Assigned && !excluded.Contains(pair.Key))
            .SelectMany<KeyValuePair<string, Variable>, string>(pair => pair.Value.Value switch
            {
                null => new[] { QuoteArgument(pair.Key) },
                [] => new[] { QuoteArgument(pair.Key + "[]") },
                var values => values.Select(value => QuoteArgument(pair.Key + "=" + value))
            }));
    }

    private static string QuoteArgument(string value)
    {
        if (value.Any(char.IsControl))
            throw new ArgumentException("Startup arguments cannot contain control characters.");
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private void DeclareLocal(string name)
    {
        if (state.Globals.TryGetValue(name, out var global))
            state.Globals[name] = global with { Assigned = false, Value = null };
        else
            Frame.Variables[name] = new Variable();
    }

    private Variable? FindVariable(string name)
    {
        if (state.Globals.TryGetValue(name, out var global))
            return global;
        for (var i = state.Frames.Count - 1; i >= 0; i--)
            if (state.Frames[i].Variables.TryGetValue(name, out var local))
                return local;
        return null;
    }

    private void Assign(string name, string[]? value)
    {
        if (state.Globals.TryGetValue(name, out var global))
            state.Globals[name] = global with { Assigned = true, Value = value };
        else
            Frame.Variables[name] = new Variable(true, value);
    }

    private void AssignMissing(string name, Variable value)
    {
        if (state.Globals.ContainsKey(name))
            state.Globals[name] = value;
        else
        {
            var owner = state.Frames.LastOrDefault(frame => frame.Variables.ContainsKey(name)) ?? state.Frames[0];
            owner.Variables[name] = value;
        }
    }

    private string[]? Lookup(string name)
    {
        var variable = FindVariable(name);
        if (variable is not { Assigned: true })
            throw new MissingVariableException(name);
        return variable.Value;
    }

    private string[]? Evaluate(JsonNode? node)
    {
        if (node is null)
            return null;
        if (node is JsonArray array)
            return array.SelectMany(item => WorkflowFiles.Values(Instruction.Text(item), Lookup) ?? []).ToArray();
        var text = Instruction.Text(node);
        var arithmetic = Arithmetic.Match(text);
        if (!arithmetic.Success)
            return WorkflowFiles.Values(text, Lookup);
        if (!int.TryParse(Expand(arithmetic.Groups[1].Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var left) ||
            !int.TryParse(Expand(arithmetic.Groups[3].Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var right))
            throw new ArgumentException($"Invalid integer operands in '{text}'.");
        return [(arithmetic.Groups[2].Value == "+" ? checked(left + right) : checked(left - right))
            .ToString(CultureInfo.InvariantCulture)];
    }

    private bool Condition(string expression)
    {
        if (expression.StartsWith("IsSet(", StringComparison.Ordinal) && expression.EndsWith(')'))
            return FindVariable(expression[6..^1]) is { Assigned: true };
        if (expression.StartsWith("Exists(", StringComparison.Ordinal) && expression.EndsWith(')'))
            return WorkflowFiles.Exists(expression[7..^1], Lookup, Source);
        var match = Comparison.Match(expression);
        if (!match.Success)
            throw new FormatException($"Invalid condition '{expression}'.");
        var left = match.Groups[1].Value.Trim();
        var right = match.Groups[3].Value.Trim();
        var actual = left.StartsWith('[') ? WorkflowFiles.Values(left, Lookup) : Lookup(left);
        var expected = right == "null" ? null : WorkflowFiles.Values(right, Lookup);
        var equal = actual is null ? expected is null :
            expected is not null && actual.SequenceEqual(expected, StringComparer.Ordinal);
        return match.Groups[2].Value == "=" ? equal : !equal;
    }

    private static string[]? Input(string? value, bool nullable, string? validator) =>
        Validate(value is null ? null : [value], validator, nullable);

    private static string[]? Validate(string[]? value, string? validator, bool nullable)
    {
        if (value is null)
        {
            if (!nullable)
                throw new ArgumentException("Null is not allowed.");
            return null;
        }
        return validator is null ? value : WorkflowFiles.Validate(validator, value);
    }

    private static string Display(string[]? value) => value is null ? "null" : string.Join(", ", value);
    private string Expand(string text) => WorkflowFiles.Substitute(text, Lookup);
    private static string DisplayValue(Instruction instruction) =>
        instruction.Action == "Global" ? "declarations" : instruction.Value;
    private void Record(Instruction instruction, string prompt, string outcome, string? result) =>
        record(new InstructionResult(Source, instruction.Action, prompt, outcome, result));
    private void Print(string value) => _output.AppendLine(value);
    private string Finish() => state.LastOutput = _output.ToString().TrimEnd();
}

internal sealed class MissingVariableException(string name)
    : Exception($"Workflow variable '{name}' is not set.")
{
    public string Variable { get; } = name;
}
