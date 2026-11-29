using Mezhs.Api.Contracts.RichUi;

namespace Mezhs.Api.RichUi;

// Registered host-only callbacks. Structural discovery and validation remain
// in RichDocumentParser; Agent Registry/Interpreter alone authorize execution.
public static class RichTagHandlers
{
    public static void Escape(RichDocumentParser parser, RichTagContent content)
    {
        if (content.IsDocumentRoot)
            parser.DispatchDirectHandlers(content);
    }
}
