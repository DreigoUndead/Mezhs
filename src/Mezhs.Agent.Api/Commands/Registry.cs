using Mezhs.Api.Contracts.RichUi;
using Mezhs.Api.RichUi;

namespace Mezhs.Agent.Commands;

public enum CommandForm
{
    Marker,
    Block
}

public enum CommandBehavior
{
    Complete,
    Shell,
    Attach
}

public sealed record CommandDefinition(
    string Name,
    CommandForm Form,
    CommandBehavior Behavior);

public static class Registry
{
    public static readonly CommandDefinition[] All =
    [
        new("DONE", CommandForm.Marker, CommandBehavior.Complete),
        new("SH", CommandForm.Block, CommandBehavior.Shell),
        new("ATTACH", CommandForm.Block, CommandBehavior.Attach)
    ];

    // Executable tag registration belongs to the Agent host. Core uses only
    // the UI catalog; both hosts continue to share the single C# parser.
    // The Agent extends the Core catalog with ordinary host-only tags.
    // Registered callbacks only collect candidates; Interpreter owns effects.
    public static readonly RichTagCatalog RichTags = RichTagRegistry.Ui.With(
        All.Select(command => new RichTagDefinition(
            command.Name,
            command.Form == CommandForm.Block ? RichTagRole.OpaqueLiteral : RichTagRole.Leaf,
            SupportedChildren: RichTagDefinition.NoChildren,
            AllowAsChild: false,
            ProcessContent: (parser, content) => Collect(parser, content, command))
        {
            Syntax = command.Form == CommandForm.Block ? RichTagSyntax.Paired : RichTagSyntax.BareMarker,
            Body = command.Form == CommandForm.Block ? RichTagBody.OpaqueFirstClose : RichTagBody.Structured
        }));

    private static void Collect(RichDocumentParser parser, RichTagContent content, CommandDefinition command)
    {
        if (content.Parameters.Count != 0)
        {
            parser.RejectTag($"Unsupported or duplicate {command.Name} attribute: {content.Parameters.Keys.First()}.");
            return;
        }
        if (content.SelfClosing)
        {
            parser.RejectTag($"{command.Name} cannot be self-closing.");
            return;
        }
        parser.AddCommandCandidate(command.Name,
            command.Form == CommandForm.Block ? content.Content : null, content.SourceSpan);
    }

    private static readonly IReadOnlyDictionary<string, CommandDefinition> ByName =
        All.ToDictionary(command => command.Name, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string name, out CommandDefinition definition) =>
        ByName.TryGetValue(name, out definition!);

    public static CommandDefinition Get(CommandBehavior behavior) =>
        All.Single(command => command.Behavior == behavior);
}
