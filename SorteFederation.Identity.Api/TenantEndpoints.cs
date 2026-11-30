namespace SorteFederation.Identity.Api;

public sealed class TenantEndpoints : IEndpointModule
{
    public void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/system/tenants", async (TenantProvisionRequest request, TenantService tenants, HumanVerification human, ClaimsPrincipal user, CancellationToken ct) =>
            {/* reCAPTCHA temporarily paused: await human.VerifyAsync(request.CaptchaToken,ct); */return Results.Json(await tenants.ProvisionAsync(request, user.UserId(), ct), statusCode: 201);})
            .RequireAuthorization(policy => policy.RequireAssertion(context => context.User.IsSystemAdmin() && context.User.HasClaim("permissions", "system.tenants.create")))
            .WithMetadata(new DataScopeMetadata("system")).WithTags("System Administration");

        var tenant = app.MapGroup("/api/v1/tenant").WithTags("Tenant Administration");

        tenant.MapGet("/integration-clients", async (IdentityDbContext db, CancellationToken ct) => Results.Ok(await db.IntegrationCredentials
            .OrderBy(x => x.Name).Select(x => new { x.Id, x.UserId, x.Name, x.Username, x.ExpiresAt, x.RevokedAt }).ToArrayAsync(ct)))
            .TenantPermission("integrations.manage");

        tenant.MapPost("/integration-clients", async (CreateIntegrationRequest request, IntegrationCredentialService credentials, HttpContext http, CancellationToken ct) =>
            Results.Json(await credentials.CreateAsync(request, Actor(http), ct), statusCode: 201)).TenantPermission("integrations.manage");

        tenant.MapDelete("/integration-clients/{id:guid}", async (Guid id, IntegrationCredentialService credentials, HttpContext http, CancellationToken ct) =>
        { await credentials.RevokeAsync(id, Actor(http), ct); return Results.NoContent(); }).TenantPermission("integrations.manage");

        tenant.MapGet("/permissions", () => Results.Ok(PermissionResolver.TenantPermissions)).TenantPermission("roles.manage");

        tenant.MapGet("/users", async (TenantService tenants, CancellationToken ct) => Results.Ok(await tenants.UsersAsync(ct))).TenantPermission("users.manage");

        tenant.MapPost("/users", async (UserCreateRequest request, TenantService tenants, HumanVerification human, HttpContext http, CancellationToken ct) =>
            {/* reCAPTCHA temporarily paused: await human.VerifyAsync(request.CaptchaToken,ct); */return Results.Json(await tenants.CreateUserAsync(request, Actor(http), ct), statusCode: 201);}).TenantPermission("users.manage");

        tenant.MapGet("/users/{id:guid}", async (Guid id, TenantService tenants, CancellationToken ct) =>
        {
            var user = await tenants.RequireUserAsync(id, ct);
            return Results.Ok(new UserSummary(user.Id, user.Username, user.Email, user.DisplayName, user.Disabled, user.TwoFactorEnabled, user.MobileNumber));
        }).TenantPermission("users.manage");

        tenant.MapGet("/users/{id:guid}/access", async (Guid id, TenantService tenants, IdentityDbContext db, PermissionResolver resolver, CancellationToken ct) =>
        {
            await tenants.RequireUserAsync(id, ct);
            return Results.Ok(new
            {
                userRoles = await db.UserRoles.Where(x => x.UserId == id).Select(x => x.RoleId).ToArrayAsync(ct),
                userGroups = await db.UserGroups.Where(x => x.UserId == id).Select(x => x.GroupId).ToArrayAsync(ct),
                userPermissions = await db.UserPermissions.Where(x => x.UserId == id).Select(x => x.PermissionId).ToArrayAsync(ct),
                effectiveAccess = await resolver.ResolveAsync(id, ct)
            });
        }).TenantPermission("users.manage");

        tenant.MapPost("/users/{id:guid}/disable", async (Guid id, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.DisableUserAsync(id, Actor(http), ct); return Results.NoContent(); }).TenantPermission("users.manage");

        tenant.MapPost("/users/{id:guid}/enable", async (Guid id, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.EnableUserAsync(id, Actor(http), ct); return Results.NoContent(); }).TenantPermission("users.manage");

        tenant.MapPut("/users/{id:guid}", async (Guid id, UserUpdateRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.UpdateUserAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("users.manage");

        tenant.MapPut("/users/{id:guid}/roles", async (Guid id, IdsRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.AssignUserRolesAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("permissions.assign");

        tenant.MapPut("/users/{id:guid}/groups", async (Guid id, IdsRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.AssignUserGroupsAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("permissions.assign");

        tenant.MapPut("/users/{id:guid}/permissions", async (Guid id, PermissionsRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.AssignUserPermissionsAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("permissions.assign");

        tenant.MapGet("/roles", async (IdentityDbContext db, CancellationToken ct) => Results.Ok(await db.Roles.OrderBy(x => x.Name).ToArrayAsync(ct))).TenantPermission("roles.manage");

        tenant.MapPost("/roles", async (RoleRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
            Results.Json(await tenants.CreateRoleAsync(request, Actor(http), ct), statusCode: 201)).TenantPermission("roles.manage");

        tenant.MapPut("/roles/{id:guid}", async (Guid id, RoleRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.UpdateRoleAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("roles.manage");

        tenant.MapGet("/roles/{id:guid}/permissions", async (Guid id, IdentityDbContext db, CancellationToken ct) =>
        {
            if (!await db.Roles.AnyAsync(x => x.Id == id, ct)) throw new IdentityFailure(404, "Role not found.");
            return Results.Ok(await db.RolePermissions.Where(x => x.RoleId == id).Select(x => x.PermissionId).ToArrayAsync(ct));
        }).TenantPermission("roles.manage");

        tenant.MapDelete("/roles/{id:guid}", async (Guid id, IdentityDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var role = await db.Roles.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new IdentityFailure(404, "Role not found.");
            if (role.IsSystem || await db.UserRoles.AnyAsync(x => x.RoleId == id, ct) || await db.GroupRoles.AnyAsync(x => x.RoleId == id, ct)) throw new IdentityFailure(409, "System or assigned roles cannot be deleted.");
            await db.RolePermissions.Where(x => x.RoleId == id).ExecuteDeleteAsync(ct);
            db.Roles.Remove(role); db.Audit(Actor(http).TenantId, Actor(http).UserId, "roles.deleted", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct); return Results.NoContent();
        }).TenantPermission("roles.manage");

        tenant.MapGet("/groups", async (IdentityDbContext db, CancellationToken ct) => Results.Ok(await db.Groups.OrderBy(x => x.Name).ToArrayAsync(ct))).TenantPermission("groups.manage");

        tenant.MapPost("/groups", async (NameRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
            Results.Json(await tenants.CreateGroupAsync(request, Actor(http), ct), statusCode: 201)).TenantPermission("groups.manage");

        tenant.MapGet("/groups/{id:guid}/access", async (Guid id, IdentityDbContext db, CancellationToken ct) =>
        {
            if (!await db.Groups.AnyAsync(x => x.Id == id, ct)) throw new IdentityFailure(404, "Group not found.");
            return Results.Ok(new
            {
                groupRoles = await db.GroupRoles.Where(x => x.GroupId == id).Select(x => x.RoleId).ToArrayAsync(ct),
                groupPermissions = await db.GroupPermissions.Where(x => x.GroupId == id).Select(x => x.PermissionId).ToArrayAsync(ct)
            });
        }).TenantPermission("groups.manage");

        tenant.MapPut("/groups/{id:guid}/roles", async (Guid id, IdsRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.AssignGroupRolesAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("permissions.assign");

        tenant.MapPut("/groups/{id:guid}/permissions", async (Guid id, PermissionsRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.AssignGroupPermissionsAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("permissions.assign");

        tenant.MapPut("/groups/{id:guid}", async (Guid id, NameRequest request, IdentityDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var group = await db.Groups.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new IdentityFailure(404, "Group not found.");
            if (!IdentityInput.NameValid(request.Name)) throw new IdentityFailure(400, "Provide a group name.");
            group.Name = request.Name.Trim(); db.Audit(Actor(http).TenantId, Actor(http).UserId, "groups.updated", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct); return Results.NoContent();
        }).TenantPermission("groups.manage");

        tenant.MapDelete("/groups/{id:guid}", async (Guid id, IdentityDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var group = await db.Groups.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new IdentityFailure(404, "Group not found.");
            if (await db.UserGroups.AnyAsync(x => x.GroupId == id, ct)) throw new IdentityFailure(409, "Unassign the group from users before deleting it.");
            await db.GroupRoles.Where(x => x.GroupId == id).ExecuteDeleteAsync(ct); await db.GroupPermissions.Where(x => x.GroupId == id).ExecuteDeleteAsync(ct);
            db.Groups.Remove(group); db.Audit(Actor(http).TenantId, Actor(http).UserId, "groups.deleted", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct); return Results.NoContent();
        }).TenantPermission("groups.manage");

        tenant.MapGet("/workspaces", async (TenantService tenants, HttpContext http, CancellationToken ct) => Results.Ok(await tenants.WorkspacesAsync(Actor(http), ct))).TenantPermission("workspaces.read");

        tenant.MapGet("/workspaces/{id:guid}", async (Guid id, TenantService tenants, HttpContext http, CancellationToken ct) => Results.Ok(await tenants.WorkspaceAsync(id, Actor(http), ct))).TenantPermission("workspaces.read");

        tenant.MapPost("/workspaces", async (NameRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
            Results.Json(await tenants.CreateWorkspaceAsync(request, Actor(http), ct), statusCode: 201)).TenantPermission("workspaces.create");

        tenant.MapPut("/workspaces/{id:guid}", async (Guid id, NameRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.UpdateWorkspaceAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("workspaces.update");

        tenant.MapPut("/workspaces/{id:guid}/members", async (Guid id, IdsRequest request, TenantService tenants, HttpContext http, CancellationToken ct) =>
        { await tenants.AssignMembersAsync(id, request, Actor(http), ct); return Results.NoContent(); }).TenantPermission("workspaces.members.manage");

        tenant.MapGet("/audit-events", async (IdentityDbContext db, CancellationToken ct) => Results.Ok(await db.AuditEvents.OrderByDescending(x => x.CreatedAt).Take(200).ToArrayAsync(ct))).TenantPermission("audit.read");

    }
    public static TenantActor Actor(HttpContext http) => (TenantActor)http.Items[typeof(TenantActor)]!;
}

public static class TenantEndpointConventions
{
    public static RouteHandlerBuilder TenantPermission(this RouteHandlerBuilder builder, string permission) => builder
        .RequireAuthorization(policy => policy.RequireClaim("tenant_id").RequireClaim("permissions", permission))
        .WithMetadata(new DataScopeMetadata("tenant"))
        .AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue("tenant_id"), out var tenantId) || http.User.IsSystemAdmin()) throw new IdentityFailure(403, "Tenant context is required.");
            var db = http.RequestServices.GetRequiredService<IdentityDbContext>();
            var resolver = http.RequestServices.GetRequiredService<PermissionResolver>();
            await using var transaction = await db.BeginTenantAsync(tenantId, http.RequestAborted);
            // Serialize tenant grant mutations and re-evaluate delegation after acquiring the lock.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM identity.tenants WHERE id = {tenantId} FOR UPDATE", http.RequestAborted);
            var userId = http.User.UserId();
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, http.RequestAborted);
            if (user is null || user.Disabled || user.PermissionVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) != http.User.FindFirstValue("permission_version")) throw new IdentityFailure(401, "Refresh access after permission changes.");
            var access = await resolver.ResolveAsync(userId, http.RequestAborted);
            if (!access.Permissions.Contains(permission)) throw new IdentityFailure(403, "Permission is required.");
            http.Items[typeof(TenantActor)] = new TenantActor(tenantId, userId, access.IsTenantAdmin, access.Permissions);
            var result = await next(context);
            await transaction.CommitAsync(http.RequestAborted);
            return result;
        });
}



