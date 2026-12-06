using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mezhs.Api.Contracts;
using Mezhs.Api.Contracts.RichUi;
using Mezhs.Api.RichUi;
using Mezhs.Configuration;
using Mezhs.Integrations;
using Mezhs.Models;
using Mezhs.Services;
using Microsoft.AspNetCore.Mvc;

namespace Mezhs;

public static class MezhsApi
{
    public static WebApplicationBuilder AddMezhsApi(
        this WebApplicationBuilder builder,
        string? listenerOverride = null)
    {
        builder.WebHost.UseUrls(listenerOverride ?? MezhsOptions.Server.Listen);
        builder.Services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddProblemDetails();
        var storageRoot = MezhsOptions.Storage.Root;
        var browserIdleMinutes = MezhsOptions.Transport.IdleMinutes;
        var electronDirectory = MezhsOptions.Transport.ElectronDirectory;
        var connections = MezhsOptions.Connections;
        builder.Services.AddSingleton(RichTagRegistry.Ui);
        builder.Services.AddSingleton(_ => new ChatStore(storageRoot));
        builder.Services.AddSingleton<ChatService>();
        builder.Services.AddSingleton(_ => new FileStore(storageRoot));
        builder.Services.AddSingleton(services => new IntegrationRegistry(connections,
            new IntegrationHost(browserIdleMinutes, electronDirectory, services.GetRequiredService<ChatStore>())));
        builder.Services.AddSingleton<MessageService>();
        builder.Services.AddHostedService<MessageService>(
            services => services.GetRequiredService<MessageService>());
        return builder;
    }

    public static WebApplication UseMezhsApi(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.Services.GetRequiredService<ChatStore>().Initialize();
        app.Services.GetRequiredService<FileStore>().Initialize();
        return app;
    }

    public static WebApplication MapMezhsApi(this WebApplication app,
        Func<IEnumerable<string>, CancellationToken, Task<IReadOnlyList<string>>>? deleteChats = null)
    {
        deleteChats ??= (ids, _) => Task.FromResult(app.Services.GetRequiredService<ChatStore>().DeleteChats(ids));

        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

        app.MapGet("/v1/connections", (IntegrationRegistry integrations) =>
            Results.Ok(integrations.GetConnections()));

        app.MapGet("/v1/integration-requests", (string? chatId, string? connectionId, long? before,
            int? limit, bool? includeAssets, ChatStore store, IntegrationRegistry integrations) =>
        {
            chatId = string.IsNullOrWhiteSpace(chatId) ? null : chatId.Trim();
            connectionId = string.IsNullOrWhiteSpace(connectionId) ? null : connectionId.Trim();
            if ((chatId is null) == (connectionId is null))
                throw new RequestValidationException("Specify one chat or one connection for request history.");
            if (before is <= 0 || limit is < 1 or > 100)
                throw new RequestValidationException("The history cursor or page size is invalid.");
            if (chatId is not null && store.GetChat(chatId) is null)
                throw new ResourceNotFoundException($"Chat '{chatId}' was not found.");
            if (connectionId is not null) integrations.Get(connectionId);
            return Results.Ok(store.GetIntegrationRequests(chatId, connectionId, before, limit ?? 50, includeAssets ?? false));
        });

        app.MapGet("/v1/connections/{connectionId}/models", async (
            string connectionId,
            IntegrationRegistry integrations,
            CancellationToken cancellationToken) =>
        {
            if (!integrations.TryGet(connectionId, out var integration))
                return Results.NotFound(new { error = $"Connection '{connectionId}' was not found." });
            try
            {
                return Results.Ok(await integration.GetModelsAsync(cancellationToken));
            }
            catch (IntegrationAuthorizationRequiredException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status401Unauthorized);
            }
        });

        // Diagnostics intentionally expose powerful browser operations, but only to local callers.
        app.MapPost("/v1/diagnostics/connections/{connectionId}/browser/{operation}", async (
            HttpContext http,
            string connectionId,
            string operation,
            JsonElement? arguments,
            IntegrationRegistry integrations,
            CancellationToken cancellationToken) =>
        {
            var remote = http.Connection.RemoteIpAddress;
            // The standalone API allows cross-origin requests elsewhere; diagnostics must not.
            var origin = http.Request.Headers.Origin.ToString();
            if (remote is null ||
                !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote) ||
                (!string.IsNullOrEmpty(origin) &&
                 (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri) || !originUri.IsLoopback)))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            if (!integrations.TryGet(connectionId, out var integration))
                return Results.NotFound(new { error = $"Connection '{connectionId}' was not found." });
            if (!IntegrationRegistry.HasDiagnostics(integration))
                return Results.BadRequest(new { error = $"Connection '{connectionId}' does not expose live diagnostics." });

            try
            {
                var result = await integration.DiagnoseAsync(
                    operation,
                    arguments ?? JsonSerializer.SerializeToElement(new { }),
                    cancellationToken);
                return Results.Ok(result);
            }
            catch (IntegrationAuthorizationRequiredException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status401Unauthorized);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/v1/files", async (
            HttpRequest request,
            IntegrationRegistry integrations,
            FileStore files,
            CancellationToken cancellationToken) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest(new { error = "multipart/form-data is required." });

            var form = await request.ReadFormAsync(cancellationToken);
            var connectionId = form["connectionId"].ToString();
            if (string.IsNullOrWhiteSpace(connectionId))
                return Results.BadRequest(new { error = "connectionId is required." });
            var integration = integrations.Get(connectionId);
            if (!integration.AllowFiles)
                return Results.BadRequest(new { error = $"Connection '{connectionId}' does not support file input." });
            var upload = form.Files.GetFile("file");
            if (upload is null)
                return Results.BadRequest(new { error = "file is required." });
            await using var content = upload.OpenReadStream();
            var file = await files.CreateAsync(
                connectionId,
                upload.FileName,
                upload.ContentType,
                content,
                FileSource.User,
                cancellationToken);
            return Results.Created($"/v1/files/{file.FileId}", FileStore.ToApi(file));
        });

        app.MapGet("/v1/files/{fileId}", (string fileId, FileStore files) =>
        {
            var file = files.Get(fileId);
            return file is null
                ? Results.NotFound(new { error = $"File '{fileId}' was not found." })
                : Results.Ok(FileStore.ToApi(file));
        });

        app.MapGet("/v1/files/{fileId}/content", (
            string fileId,
            bool? download,
            FileStore files) =>
        {
            var file = files.Get(fileId);
            if (file is null)
                return Results.NotFound(new { error = $"File '{fileId}' was not found." });
            return Results.File(
                files.GetContentPath(file),
                file.ContentType,
                download == true ? file.Name : null,
                enableRangeProcessing: true);
        });

        app.MapGet("/v1/chats", (string? connectionId, ChatService chats) =>
            Results.Ok(chats.GetChats(connectionId)));

        app.MapPost("/v1/chats", (CreateChatRequest request, ChatService chats) =>
        {
            var chat = chats.Create(request);
            return Results.Created($"/v1/chats/{chat.ChatId}", chat);
        });

        app.MapDelete("/v1/chats", async (
            [FromBody] DeleteChatsRequest request,
            CancellationToken cancellationToken) =>
            Results.Ok(new { deletedChatIds = await deleteChats(request.ChatIds ?? [], cancellationToken) }));

        app.MapDelete("/v1/chats/{chatId}", async (
            string chatId,
            CancellationToken cancellationToken) =>
        {
            await deleteChats([chatId], cancellationToken);
            return Results.NoContent();
        });

        app.MapGet("/v1/categories", (ChatStore chats) =>
            Results.Ok(chats.GetCategories()));

        app.MapPost("/v1/categories", (CreateCategoryRequest request, ChatStore chats) =>
        {
            var category = chats.CreateCategory(request.Name);
            return Results.Created($"/v1/categories/{category.CategoryId}", category);
        });

        app.MapPut("/v1/categories/{categoryId}", (
            string categoryId,
            UpdateCategoryRequest request,
            ChatStore chats) => Results.Ok(chats.RenameCategory(categoryId, request.Name)));

        app.MapDelete("/v1/categories/{categoryId}", (string categoryId, ChatStore chats) =>
        {
            chats.DeleteCategory(categoryId);
            return Results.NoContent();
        });

        app.MapPost("/v1/connections/{connectionId}/login", async (
            string connectionId,
            IntegrationRegistry integrations,
            CancellationToken cancellationToken) =>
        {
            if (!integrations.TryGet(connectionId, out var integration))
                return Results.NotFound(new { error = $"Connection '{connectionId}' was not found." });
            if (!IntegrationRegistry.HasLogin(integration))
                return Results.BadRequest(new { error = $"Connection '{connectionId}' does not support login." });

            await integration.LoginAsync(cancellationToken);
            return Results.Ok(new { connectionId, status = "ready" });
        });

        app.MapPost("/v1/connections/{connectionId}/browser", async (
            string connectionId,
            IntegrationRegistry integrations,
            CancellationToken cancellationToken) =>
        {
            if (!integrations.TryGet(connectionId, out var integration))
                return Results.NotFound(new { error = $"Connection '{connectionId}' was not found." });
            if (!IntegrationRegistry.HasLogin(integration))
                return Results.BadRequest(new { error = $"Connection '{connectionId}' does not have an account browser." });

            await integration.OpenBrowserAsync(cancellationToken);
            return Results.Ok(new { connectionId, status = "open" });
        });

        app.MapPost("/v1/messages", (PostMessageRequest request, MessageService messages) =>
        {
            var message = messages.Post(request);
            return Results.Accepted($"/v1/messages/{message.MessageId}", message);
        });

        app.MapPost("/v1/messages/{messageId}/replay", (string messageId, MessageService messages) =>
        {
            var message = messages.Replay(messageId);
            return Results.Accepted($"/v1/messages/{message.MessageId}", message);
        });

        app.MapGet("/v1/messages/{messageId}", (string messageId, MessageService messages) =>
        {
            var message = messages.Get(messageId);
            return message is null
                ? Results.NotFound(new { error = $"Message '{messageId}' was not found." })
                : Results.Ok(message);
        });

        app.MapGet("/v1/chats/{chatId}", (string chatId, ChatService chats) =>
            Results.Ok(chats.Get(chatId)));

        app.MapPatch("/v1/chats/{chatId}", (
            string chatId,
            UpdateChatRequest request,
            ChatStore chats) => Results.Ok(request.Title is null
                ? chats.SetChatCategory(chatId, request.CategoryId)
                : chats.RenameChat(chatId, request.Title)));

        app.MapGet("/v1/chats/{chatId}/messages", (string chatId, ChatService chats) =>
            Results.Ok(chats.GetMessages(chatId)));

        return app;
    }
}
