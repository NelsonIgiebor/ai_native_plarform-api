using System.Security.Claims;
using Microsoft.EntityFrameworkCore;  

namespace SorteFederation.Identity.Api;

public sealed class AppPrincipalEndpoints : IEndpointModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/approval-principals/me", async (ClaimsPrincipal user, IdentityDbContext db, CancellationToken ct) =>
        {
            if (!Guid.TryParse(user.FindFirstValue("tenant_id"), out var tenant)) return Results.NotFound();
            var actor = user.UserId(); await using var tx = await db.BeginTenantAsync(tenant, ct);

            if (!await db.Users.AnyAsync(x => x.Id == actor && !x.Disabled, ct)) return Results.NotFound();

            var groups = db.UserGroups.Where(x => x.UserId == actor).Select(x => x.GroupId);

            var roles = db.UserRoles.Where(x => x.UserId == actor).Select(x => x.RoleId).Union(db.GroupRoles.Where(x => groups.Contains(x.GroupId)).Select(x => x.RoleId));

            return Results.Ok(new { userId = actor, groups = await groups.ToArrayAsync(ct), roles = await roles.ToArrayAsync(ct) });

        }).RequireServicePermission("api.access", tenantRequired: true).WithTags("Approval Principals");
        // Read-only existence proof for assigning roles inside a built application.
        // This does not expose profile/credential data or grant tenant identity administration.
        app.MapGet("/api/v1/app-principals/tenants/{tenantId:guid}/users/{id:guid}", async (Guid tenantId, Guid id, ClaimsPrincipal user, IdentityDbContext db, CancellationToken ct) =>
        {
            if (tenantId == Guid.Empty || id == Guid.Empty || !user.IsSystemAdmin() && user.FindFirstValue("tenant_id") != tenantId.ToString()) return Results.NotFound();
            await using var tx = await db.BeginTenantAsync(tenantId, ct);
            return await db.Users.AsNoTracking().AnyAsync(x => x.Id == id && !x.Disabled, ct) ? Results.NoContent() : Results.NotFound();
        }).RequireServicePermission("applications.roles.manage").WithTags("Application Principals");
    }
}
