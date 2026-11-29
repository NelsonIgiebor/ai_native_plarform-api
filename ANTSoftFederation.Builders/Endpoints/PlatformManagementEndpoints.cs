using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Services;
namespace SorteFederation.Builders.Endpoints;
public sealed class PlatformManagementEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapPlatformManagementEndpoints(endpoints);

public static IEndpointRouteBuilder MapPlatformManagementEndpoints(IEndpointRouteBuilder e)
    {
        e.MapPost("/feature-flags", async (CreateFeatureFlagRequest request, PlatformRuntimeService service,
            ClaimsPrincipal user, CancellationToken token) =>
        {
            try
            {
                var flag = await service.AddFeatureFlag(request, user, token);
                return Results.Created($"/api/v1/feature-flags/{flag.ApplicationId}/{flag.Key}", flag);
            }
            catch (KeyNotFoundException) { return Results.NotFound(new { error = "Application was not found for this tenant." }); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
        }).RequireAuthorization().WithTags("Platform Management");
        e.MapGet("/feature-flags/{applicationId:guid}/{key}", (Guid applicationId, string key, Guid tenantId, FeatureFlagService s, ClaimsPrincipal user, CancellationToken t) => s.IsEnabledAsync(tenantId, applicationId, key, user, t)).RequireAuthorization().WithTags("Platform Management");
        return e;
    }
}
