using Microsoft.AspNetCore.Authorization;
using System.Text.Json;
using UppaFederation.Builders.Services.Published;

namespace UppaFederation.Builders.Endpoints;

public static class PublishedApplicationAiEndpoints
{
    public static readonly AuthorizationPolicy RuntimeUserPolicy = new AuthorizationPolicyBuilder(
        "BuilderAppUser", JwtBearerDefaults.AuthenticationScheme, "BuilderWorkspace")
        .RequireAuthenticatedUser().Build();

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var runtime = endpoints.MapGroup("/published-runtime").RequireAuthorization(RuntimeUserPolicy)
            .WithTags("Published application AI");

        runtime.MapPost("/assistant", async (PublishedUiRequest request, ClaimsPrincipal user,
            PublishedApplicationAiService service, CancellationToken token) =>
        {
            if (request.ApplicationId == Guid.Empty) return Results.BadRequest("Application is required.");
            return Results.Ok(await service.Generate(request.ApplicationId, request.Prompt, user, token));
        }).WithName("GeneratePublishedApplicationUi");

        runtime.MapPost("/assistant/{applicationId:guid}/agent-query", async (Guid applicationId,
            PublishedAgentQueryRequest request, ClaimsPrincipal user, PublishedApplicationAgentService service,
            CancellationToken token) =>
        {
            var answer = await service.AskAsync(applicationId, request.Prompt, user, token);
            return Results.Ok(new { answer, applicationId });
        }).WithName("QueryPublishedApplicationWithAgent");

        runtime.MapPost("/assistant/{applicationId:guid}/ag-ui", async (Guid applicationId,
            HttpRequest request, HttpResponse response, ClaimsPrincipal user,
            PublishedApplicationAiService service, ILoggerFactory loggerFactory, CancellationToken token) =>
        {
            if (request.ContentLength is > 1_000_000)
                return Results.BadRequest(new { error = "The chat request is too large." });

            using var body = await JsonDocument.ParseAsync(request.Body, cancellationToken: token);
            var root = body.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array ||
                messages.GetArrayLength() is 0 or > 100)
                return Results.BadRequest(new { error = "A chat message is required." });

            var prompt = messages.EnumerateArray().Reverse()
                .Where(message => message.ValueKind == JsonValueKind.Object &&
                    message.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.String && role.GetString() == "user")
                .Select(ReadText).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 5000)
                return Results.BadRequest(new { error = "Enter a request of 1–5,000 characters." });

            var threadId = ReadId(root, "threadId");
            var runId = ReadId(root, "runId");
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache, no-transform";
            response.Headers.Append("X-Accel-Buffering", "no");
            await WriteEvent(response, new { type = "RUN_STARTED", threadId, runId }, token);
            try
            {
                var generated = await service.Generate(applicationId, prompt, user, token);
                var messageId = Guid.NewGuid().ToString("N");
                await WriteEvent(response, new { type = "TEXT_MESSAGE_START", messageId, role = "assistant" }, token);
                var resultJson = JsonSerializer.SerializeToElement(generated, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                var answer = resultJson.TryGetProperty("answer", out var answerValue) ? answerValue.GetString() ?? "" : "Your view is ready.";
                await WriteEvent(response, new { type = "TEXT_MESSAGE_CONTENT", messageId, delta = answer }, token);
                await WriteEvent(response, new { type = "TEXT_MESSAGE_END", messageId }, token);
                await WriteEvent(response, new { type = "CUSTOM", name = "published_ui", value = generated }, token);
                await WriteEvent(response, new { type = "RUN_FINISHED", threadId, runId }, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or KeyNotFoundException)
            {
                await WriteEvent(response, new { type = "RUN_ERROR", message = exception.Message,
                    code = exception is UnauthorizedAccessException ? "FORBIDDEN" : exception is KeyNotFoundException ? "NOT_FOUND" : "INVALID_REQUEST",
                    threadId, runId }, token);
            }
            catch (Exception exception)
            {
                loggerFactory.CreateLogger("PublishedApplicationAssistant").LogError(exception,
                    "AG-UI assistant run failed for application {ApplicationId}.", applicationId);
                await WriteEvent(response, new { type = "RUN_ERROR", message = "The assistant could not complete this request. Please try again.",
                    code = "ASSISTANT_ERROR", threadId, runId }, token);
            }
            return Results.Empty;
        }).WithName("StreamPublishedApplicationAssistant");

        runtime.MapGet("/favourites", async (Guid applicationId, ClaimsPrincipal user,
            PublishedApplicationAiService service, CancellationToken token) =>
            Results.Ok(await service.ListFavourites(applicationId, user, token)))
            .WithName("ListPublishedApplicationFavourites");

        runtime.MapPost("/favourites", async (SaveUserFavouriteRequest request, ClaimsPrincipal user,
            PublishedApplicationAiService service, CancellationToken token) =>
            Results.Ok(await service.SaveFavourite(null, request, user, token)))
            .WithName("CreatePublishedApplicationFavourite");

        runtime.MapPut("/favourites/{favouriteId:guid}", async (Guid favouriteId, SaveUserFavouriteRequest request,
            ClaimsPrincipal user, PublishedApplicationAiService service, CancellationToken token) =>
            Results.Ok(await service.SaveFavourite(favouriteId, request, user, token)))
            .WithName("UpdatePublishedApplicationFavourite");

        runtime.MapGet("/favourites/{favouriteId:guid}", async (Guid favouriteId, Guid applicationId,
            ClaimsPrincipal user, PublishedApplicationAiService service, CancellationToken token) =>
            Results.Ok(await service.OpenFavourite(applicationId, favouriteId, user, token)))
            .WithName("OpenPublishedApplicationFavourite");

        runtime.MapDelete("/favourites/{favouriteId:guid}", async (Guid favouriteId, Guid applicationId,
            ClaimsPrincipal user, PublishedApplicationAiService service, CancellationToken token) =>
            await service.DeleteFavourite(applicationId, favouriteId, user, token) ? Results.NoContent() : Results.NotFound())
            .WithName("DeletePublishedApplicationFavourite");
    }

    public sealed record PublishedAgentQueryRequest(string Prompt);

    private static string ReadId(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) && value.GetString()!.Length <= 128
            ? value.GetString()! : Guid.NewGuid().ToString("N");

    private static string ReadText(JsonElement message)
    {
        if (!message.TryGetProperty("content", out var content)) return "";
        if (content.ValueKind == JsonValueKind.String) return content.GetString() ?? "";
        if (content.ValueKind != JsonValueKind.Array) return "";
        return string.Join("\n", content.EnumerateArray()
            .Where(part => part.ValueKind == JsonValueKind.Object && part.TryGetProperty("type", out var type) &&
                type.ValueKind == JsonValueKind.String && type.GetString() == "text")
            .Select(part => part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null)
            .Where(text => !string.IsNullOrWhiteSpace(text)));
    }

    private static async Task WriteEvent(HttpResponse response, object value, CancellationToken token)
    {
        await response.WriteAsync("data: ", token);
        await JsonSerializer.SerializeAsync(response.Body, value, new JsonSerializerOptions(JsonSerializerDefaults.Web), token);
        await response.WriteAsync("\n\n", token);
        await response.Body.FlushAsync(token);
    }
}
