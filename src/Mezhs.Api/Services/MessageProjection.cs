using Mezhs.Api.Contracts;
using Mezhs.Api.RichUi;
using Mezhs.Models;

namespace Mezhs.Services;

internal static class MessageProjection
{
    public static T To<T>(StoredMessage message, RichTagCatalog tags,
        IReadOnlyList<ApiFile>? files = null, ApiMessage? reply = null)
    {
        var constructor = typeof(T).GetConstructors().Single();
        var arguments = constructor.GetParameters().Select(parameter => parameter.Name switch
        {
            nameof(ApiMessage.Origin) => NormalizeOrigin(message),
            nameof(ApiMessage.Document) => IsAssistant(message) && message.Status == MessageStatus.Completed
                ? new RichDocumentParser(tags).Parse(message.Content).Document : null,
            nameof(ApiMessage.Files) => files,
            nameof(ApiMessage.Reply) => reply,
            string name => (typeof(StoredMessage).GetProperty(name)
                ?? throw new InvalidOperationException($"No source for {typeof(T).Name}.{name}."))
                .GetValue(message),
            null => throw new InvalidOperationException($"Unnamed constructor parameter on {typeof(T).Name}.")
        });
        return (T)constructor.Invoke(arguments.ToArray());
    }

    public static string NormalizeOrigin(StoredMessage message)
    {
        var assistant = IsAssistant(message);
        var origin = message.Origin?.Trim();
        return string.IsNullOrEmpty(origin) || (assistant &&
            string.Equals(origin, "human", StringComparison.OrdinalIgnoreCase))
            ? (assistant ? "assistant" : "human") : origin;
    }

    private static bool IsAssistant(StoredMessage message) =>
        string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase);
}
