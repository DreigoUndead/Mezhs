using System.Text.Json;
using System.Net.Http;
using System.Text.Json.Serialization;
using Mezhs.Integrations.Browser;

namespace Mezhs.Integrations.ChatGpt;

public sealed record ChatGptModelCatalogProbe(
    IReadOnlyList<ChatGptModelVersionProbe>? Versions,
    IReadOnlyList<ChatGptModelProbe>? Models)
{
    // Mirror the provider's existing picker semantics without duplicating HTTP/JSON
    // handling in JavaScript. Preserve native model+effort identifiers and ordering.
    public IReadOnlyList<IntegrationModel> ToModels()
    {
        var result = new List<IntegrationModel>();
        void Add(string? id, string? name) =>
            result.Add(new IntegrationModel(id?.Trim(), name?.Trim() ?? ""));

        foreach (var version in Versions ?? [])
        {
            if (version.Enabled == false) continue;
            var versionName = FirstNonempty(version.DisplayName, version.DisplayText);
            if (version.IntelligencePresets is { Count: > 0 } presets)
            {
                foreach (var preset in presets)
                {
                    if (preset.PresetType != "available" || preset.Enabled == false) continue;
                    var model = preset.ModelSlug?.Trim();
                    var effort = preset.ThinkingEffort?.Trim();
                    var id = string.IsNullOrEmpty(effort) ? model : ChatGptModelSelection.Id(model ?? "", effort);
                    var title = FirstNonempty(preset.SelectedDisplayTitle, preset.Title);
                    Add(id, string.Join(" · ", new[] { versionName, title }
                        .Where(name => !string.IsNullOrEmpty(name))));
                }
            }
            else
            {
                var model = version.Slugs?.Select(s => s?.Trim())
                    .FirstOrDefault(s => !string.IsNullOrEmpty(s));
                Add(model, string.IsNullOrEmpty(versionName) ? model : versionName);
            }
        }
        var versions = IntegrationModel.Normalize(result).ToArray();
        if (versions.Length > 0) return versions;

        result.Clear();
        foreach (var model in Models ?? [])
            Add(FirstNonempty(model.Slug, model.Id),
                FirstNonempty(model.Title, model.DisplayName, model.Name, model.Slug, model.Id));
        return IntegrationModel.Normalize(result).ToArray();
    }

    public IReadOnlyList<IntegrationModel> ToSelectableModels() =>
        IntegrationModel.Selectable(ToModels());

    private static string FirstNonempty(params string?[] values) =>
        values.Select(value => value?.Trim())
            .FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? "";
}

public sealed record ChatGptModelVersionProbe(
    string? Id,
    [property: JsonPropertyName("display_text_for_intelligence")] string? DisplayName,
    [property: JsonPropertyName("display_text")] string? DisplayText = null,
    bool? Enabled = null,
    IReadOnlyList<string>? Slugs = null,
    [property: JsonPropertyName("intelligence_presets")]
    IReadOnlyList<ChatGptModelPresetProbe>? IntelligencePresets = null);

public sealed record ChatGptModelPresetProbe(
    [property: JsonPropertyName("preset_type")] string? PresetType,
    bool? Enabled,
    [property: JsonPropertyName("model_slug")] string? ModelSlug,
    [property: JsonPropertyName("thinking_effort")] string? ThinkingEffort,
    [property: JsonPropertyName("selected_display_title")] string? SelectedDisplayTitle,
    string? Title);

public sealed record ChatGptModelProbe(
    string? Slug, string? Title,
    string? Id = null,
    [property: JsonPropertyName("display_name")] string? DisplayName = null,
    string? Name = null);

public sealed record ChatGptProjectsPage(
    IReadOnlyList<ChatGptProjectItem>? Items,
    string? Cursor);

public sealed record ChatGptProjectItem(ChatGptProjectNode? Gizmo);

public sealed record ChatGptProjectNode(
    string? Id = null,
    ChatGptProjectDisplay? Display = null,
    ChatGptProjectNode? Gizmo = null);

public sealed record ChatGptProjectDisplay(string? Name);

public sealed class ChatGptEndpoints : BrowserEndpoints
{
    public override bool CacheModels => true;
    public override bool AllowFiles => true;
    public override bool CanContinue(ChatContext chat) => base.CanContinue(chat) && !string.IsNullOrWhiteSpace(chat.RemoteParentMessageId);

    public override HttpEndpoint<object, ModelCatalog> Models { get; } = new(HttpMethod.Get,
        "/backend-api/models?history_and_training_disabled=false", Interpret: body =>
        {
            var catalog = JsonSerializer.Deserialize<ChatGptModelCatalogProbe>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidOperationException("HTTP response was empty or could not be decoded.");
            return new(catalog.ToModels(), catalog);
        });

    public override HttpEndpoint<object, ModelCatalog> BindModels(string? accountMarker) => Models with
    {
        NativeArgs = accountMarker is null ? null : new { AccountMarker = accountMarker }
    };

    public override async Task<BrowserTurnEndpoints> CreateTurnAsync(BrowserHttpExecutor http,
        IntegrationConnection connection, ChatContext chat, PromptRequest request, bool isNew, string? accountMarker, CancellationToken cancellationToken)
    {
        var settings = (ChatGptAccountSettings)connection.Settings;
        var workspace = settings.Workspace;
        if (isNew && !string.IsNullOrWhiteSpace(workspace))
        {
            if (settings.TemporaryChat)
                throw new InvalidOperationException("ChatGPT temporary chat with a project has not been verified and is not supported by this integration.");
            chat.ReportActivity?.Invoke(new("preparing", "Resolving ChatGPT project."));
        }
        var project = isNew ? await ResolveProjectIdAsync(http, workspace, cancellationToken) : null;
        return new ChatGptAccountProtocol(chat, request, isNew, project, accountMarker, settings.TemporaryChat);
    }

    internal static HttpEndpoint<object, ChatGptProjectsPage> Projects(string? cursor) =>
        new(HttpMethod.Get, "/backend-api/gizmos/snorlax/sidebar?conversations_per_gizmo=0" +
            (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));

    private static async Task<string?> ResolveProjectIdAsync(
        BrowserHttpExecutor executor,
        string? projectName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(projectName))
            return null;

        var matches = new List<string>();
        string? cursor = null;
        do
        {
            var page = await executor.CallAsync(
                Projects(cursor), request: null,
                cancellationToken: cancellationToken);
            foreach (var item in page.Items ?? [])
            {
                var project = item.Gizmo?.Gizmo ?? item.Gizmo;
                var id = project?.Id ?? "";
                var name = project?.Display?.Name?.Trim() ?? "";
                if (id.StartsWith("g-p-", StringComparison.Ordinal) &&
                    name.Equals(projectName.Trim(), StringComparison.OrdinalIgnoreCase))
                    matches.Add(id);
            }
            cursor = string.IsNullOrEmpty(page.Cursor) ? null : page.Cursor;
        } while (cursor is not null);
        if (matches.Count == 1)
            return matches[0];

        throw new InvalidOperationException(matches.Count == 0
            ? $"ChatGPT project '{projectName}' was not found."
            : $"ChatGPT project '{projectName}' is ambiguous.");
    }
}
