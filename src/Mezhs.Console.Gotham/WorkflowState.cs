using System.Text.Json.Nodes;

namespace Mezhs.Console.Gotham;

internal sealed class WorkflowState
{
    public Dictionary<string, Variable> Globals { get; set; } = new(StringComparer.Ordinal);
    public List<ProcedureFrame> Frames { get; set; } = [];
    public PendingInstruction? Pending { get; set; }
    public string LastOutput { get; set; } = "";
    public string? RestartFile { get; set; }
    public bool Ended { get; set; }
    public long Position { get; set; } = -1;
}

internal sealed record Variable(
    bool Assigned = false,
    string[]? Value = null,
    string? Question = null,
    string? Validator = null,
    bool Nullable = false,
    string[]? Options = null,
    string? Default = null);

internal sealed class ProcedureFrame
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Source { get; set; } = "";
    public Dictionary<string, Variable> Variables { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, JsonArray> Handlers { get; set; } = new(StringComparer.Ordinal);
    public List<InstructionBlock> Blocks { get; set; } = [];
    public bool External { get; set; }
    public PendingInstruction? Suspended { get; set; }
}

internal sealed class InstructionBlock
{
    public JsonArray Instructions { get; set; } = new();
    public int Index { get; set; }
    public string? Source { get; set; }
    public string? HandlerId { get; set; }
    public bool ParentAdvanced { get; set; }
    public string? RetryPrompt { get; set; }
}

internal sealed class PendingInstruction
{
    public string Kind { get; set; } = "Response";
    public string Prompt { get; set; } = "";
    public string[] Options { get; set; } = [];
    public bool RequiresResult { get; set; }
    public string? Variable { get; set; }
    public string? Default { get; set; }

    internal IEnumerable<string> DisplayLines()
    {
        yield return Prompt;
        if (Default is not null)
            yield return $"Default: {Default}";
        for (var i = 0; i < Options.Length; i++)
            yield return $"{i + 1} - {Options[i]}";
    }
}

internal sealed record WorkflowView(string Output, PendingInstruction? Pending, string StateToken);

internal sealed record InstructionResult(
    string Source, string Action, string Instruction, string Outcome, string? Result);
