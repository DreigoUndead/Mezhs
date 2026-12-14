namespace Mezhs.Integrations;

public sealed class IntegrationLimits
{
    public int MaxParallel { get; set; } = 1;
    public int MinInterval { get; set; }
}

public class ConnectionSettings
{
    public string? DefaultModel { get; set; }
}

public sealed record IntegrationConnection(
    string Id,
    string Name,
    string Type,
    ConnectionSettings Settings,
    IntegrationLimits? Limits = null);

public sealed record IntegrationModel(string? Id, string Name)
{
    public static IEnumerable<IntegrationModel> Normalize(IEnumerable<IntegrationModel> models) =>
        models.Where(model => !string.IsNullOrWhiteSpace(model.Id) &&
                              !string.IsNullOrWhiteSpace(model.Name))
            .DistinctBy(model => model.Id, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<IntegrationModel> Selectable(IEnumerable<IntegrationModel> models) =>
        [new("default", "Default"), ..Normalize(models)
            .Where(model => !string.Equals(model.Id, "default", StringComparison.OrdinalIgnoreCase))];
}

public sealed class IntegrationAuthorizationRequiredException(string message)
    : InvalidOperationException(message);

public interface IIntegrationHost
{
    string GetConnectionRoot(string connectionId);
    IntegrationHttpClient CreateProviderHttpClient(string connectionId, Uri origin, string? messageId) =>
        throw new NotSupportedException("This host does not provide direct provider HTTP.");
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class IntegrationAttribute(string type) : Attribute
{
    public string Type { get; } = type;
    public Type SettingsType { get; set; } = typeof(ConnectionSettings);
}

public interface IConversationContextOwner
{
    Task RetainConversationAsync(string chatId);
    Task ReleaseConversationAsync(string chatId);
}

public sealed record IntegrationInputFile(
    string FileId,
    string Path,
    string Name,
    string ContentType,
    long Size);

public sealed record IntegrationOutputFile(
    string Path,
    string Name,
    string ContentType,
    bool DeleteAfterImport = true);

public enum IntegrationAdmissionWaitReason { Capacity, Spacing }

public sealed record IntegrationActivity(
    string State,
    string? Detail = null);
