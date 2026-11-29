using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Services;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SorteFederation.Builders.Endpoints;

public sealed class RulesEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapRulesEndpoints(endpoints);

public static IEndpointRouteBuilder MapRulesEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/rules/evaluate", async (EvaluateRulesRequest request, ClaimsPrincipal user,
            RulesRuntimeService service, BuilderDbContext db, BuilderAuthorizationService authorization,
            CancellationToken token) =>
        {
            if (!BuilderApplicationCreationPolicy.CanGenerateForTenant(user, request.TenantId, out var tenantId))
                return Results.Forbid();
            if (!string.IsNullOrWhiteSpace(request.RulesJson))
            {
                try
                {
                    using var definition = JsonDocument.Parse(request.RulesJson);
                    if (definition.RootElement.TryGetProperty("objectId", out var objectIdNode))
                    {
                        if (objectIdNode.ValueKind != JsonValueKind.String || !Guid.TryParse(objectIdNode.GetString(), out var objectId))
                            return Results.BadRequest(new { error = "Rule objectId must be a valid identifier." });
                        var scope = await db.Objects.AsNoTracking().Where(x => x.Id == objectId && x.TenantId == tenantId)
                            .Select(x => new { x.ApplicationId }).SingleOrDefaultAsync(token);
                        if (scope is null) return Results.NotFound();
                        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
                            x.Id == scope.ApplicationId && x.TenantId == tenantId, token);
                        if (app is null || !ApplicationEditingPolicy.CanView(user, app)) return Results.Forbid();
                        try { await authorization.EnsureObjectAccess(tenantId, objectId, "read", user, token); }
                        catch (UnauthorizedAccessException) { return Results.Forbid(); }
                    }
                }
                catch (JsonException) { return Results.BadRequest(new { error = "RulesJson must be valid JSON." }); }
            }
            return Results.Ok(await service.EvaluateAsync(request with { TenantId = tenantId }, user, token));
        })
            .WithTags("Rules");
        return endpoints;
    }
}
