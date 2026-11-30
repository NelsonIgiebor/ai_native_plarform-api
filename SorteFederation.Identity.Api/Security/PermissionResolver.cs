
namespace SorteFederation.Identity.Api.Security;

public sealed record EffectiveAccess(bool IsTenantAdmin, string[] Permissions, string AccountKind = "Enterprise");

public sealed class PermissionResolver(IdentityDbContext db)
{
    public static readonly string[] TenantPermissions = ["users.manage", "groups.manage", "roles.manage", "permissions.assign", "workspaces.read", "workspaces.create", "workspaces.update", "workspaces.members.manage", "audit.read", "integrations.manage", "api.access", "mcp.access", "rules.evaluate", "integrations.execute", "workflows.execute", "workflows.read", "metadata.read", "metadata.write", "notifications.send", "payments.create", "payments.read", "payments.refund", "payments.meter", "payments.subscriptions.manage", "applications.publish", "applications.roles.manage"];
    public static readonly string[] SystemPermissions = ["system.tenants.create", "apps.manage.all"];

    public static readonly string[] IndividualPermissions = TenantPermissions.Where(p => !new[]{"users.manage","groups.manage","roles.manage","permissions.assign","workspaces.members.manage","audit.read"}.Contains(p)).ToArray();
    // Caller must establish the tenant transaction before evaluating grants.
    public async Task<EffectiveAccess> ResolveAsync(Guid userId, CancellationToken ct)
    {
        var groupIds = db.UserGroups.Where(x => x.UserId == userId).Select(x => x.GroupId);
        var roleIds = db.UserRoles.Where(x => x.UserId == userId).Select(x => x.RoleId)
            .Union(db.GroupRoles.Where(x => groupIds.Contains(x.GroupId)).Select(x => x.RoleId));
        var permissions = await db.UserPermissions.Where(x => x.UserId == userId).Select(x => x.PermissionId)
            .Union(db.GroupPermissions.Where(x => groupIds.Contains(x.GroupId)).Select(x => x.PermissionId))
            .Union(db.RolePermissions.Where(x => roleIds.Contains(x.RoleId)).Select(x => x.PermissionId))
            .OrderBy(x => x).ToArrayAsync(ct);
        var admin = await db.Roles.AnyAsync(x => roleIds.Contains(x.Id) && x.IsTenantAdmin, ct);
        var account = await db.Tenants.AsNoTracking().SingleAsync(ct);
        if(account.AccountKind == "Individual") return new(false,permissions.Intersect(IndividualPermissions).ToArray(),"Individual");
        return new(admin, permissions, account.AccountKind);
    }
}

