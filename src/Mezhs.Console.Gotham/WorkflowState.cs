using System.Text.Json.Nodes;

namespace Mezhs.Console.Gotham;

internal sealed class WorkflowState
{
    public List<ProcedureFrame> Frames { get; set; } = [];
    public PendingInstruction? Pending { get; set; }
    public string LastOutput { get; set; } = "";
    public bool Ended { get; set; }
    public long Revision { get; set; }
    public int ExportedResults { get; set; }
    public WorkflowStart? Restart { get; set; }
}

internal sealed record WorkflowStart(string Project, string? EntryPoint, bool Interactive);

internal sealed class ProcedureFrame
{
    public string Source { get; set; } = "";
    public Dictionary<string, string[]> Variables { get; set; } = new();
    public JsonObject Global { get; set; } = new();
    public List<InstructionBlock> Blocks { get; set; } = [];
}

internal sealed class InstructionBlock
{
    public JsonArray Instructions { get; set; } = new();
    public int Index { get; set; }
}

internal sealed class PendingInstruction
{
    public string Prompt { get; set; } = "";
    public string[] Options { get; set; } = [];
    public bool RequiresResult { get; set; }
    public string? Variable { get; set; }
}

internal sealed record InstructionResult(
    string Source, string Action, string Instruction, string Outcome, string? Result);
