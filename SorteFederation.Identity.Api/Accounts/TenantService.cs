
using Group = SorteFederation.Identity.Api.Persistence.Group;

namespace SorteFederation.Identity.Api.Accounts;

public sealed record TenantActor(Guid TenantId, Guid UserId, bool IsTenantAdmin, string[] Permissions);

public sealed class TenantService(IdentityDbContext db, PasswordHasher passwords, TimeProvider clock)
{
    public async Task<object> ProvisionAsync(TenantProvisionRequest request, Guid systemAdminId, CancellationToken ct)
    {
        IdentityInput.Account(request.Username, request.Email, request.DisplayName, request.Password);
        if (!IdentityInput.NameValid(request.TenantName)) throw new IdentityFailure(400, "Provide a tenant name.");
        var tenantId = Guid.NewGuid(); var userId = Guid.NewGuid(); var workspaceId = Guid.NewGuid();
        await using var transaction = await db.BeginTenantAsync(tenantId, ct);
        db.Tenants.Add(new() { Id = tenantId, Name = request.TenantName.Trim(), CreatedAt = clock.GetUtcNow() });
        var tenantAdmin = NewUser(userId, tenantId, request.Username, request.Email, request.DisplayName, request.Password); tenantAdmin.MobileNumber = IdentityInput.Mobile(request.MobileNumber); db.Users.Add(tenantAdmin);
        var admin = new Role { Id = Guid.NewGuid(), TenantId = tenantId, Name = "TenantAdmin", IsSystem = true, IsTenantAdmin = true };
        var viewer = new Role { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Viewer", IsSystem = true };
        db.Roles.AddRange(admin, viewer);
        db.RolePermissions.AddRange(PermissionResolver.TenantPermissions.Select(p => new RolePermission { TenantId = tenantId, RoleId = admin.Id, PermissionId = p }));
        db.RolePermissions.Add(new() { TenantId = tenantId, RoleId = viewer.Id, PermissionId = "workspaces.read" });
        db.UserRoles.Add(new() { TenantId = tenantId, UserId = userId, RoleId = admin.Id });
        db.Workspaces.Add(new() { Id = workspaceId, TenantId = tenantId, Name = "Default workspace", CreatedAt = clock.GetUtcNow() });
        db.Members.Add(new() { TenantId = tenantId, WorkspaceId = workspaceId, UserId = userId });
        db.Audit(tenantId, systemAdminId, "system.tenant.provisioned", clock.GetUtcNow());
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return new { tenantId, tenantAdminId = userId, workspaceId };
    }

    private IdentityUser NewUser(Guid id, Guid tenantId, string username, string email, string name, string password) => new()
    {
        Id = id, TenantId = tenantId, Username = username, NormalizedUsername = IdentityInput.Normalize(username), Email = email.Trim(),
        NormalizedEmail = IdentityInput.Normalize(email), DisplayName = name.Trim(), PasswordHash = passwords.Hash(password)
    };

    public Task<UserSummary[]> UsersAsync(CancellationToken ct) => db.Users.OrderBy(x => x.Username)
        .Select(x => new UserSummary(x.Id, x.Username, x.Email, x.DisplayName, x.Disabled, x.TwoFactorEnabled, x.MobileNumber)).ToArrayAsync(ct);

    public async Task<UserSummary> CreateUserAsync(UserCreateRequest request, TenantActor actor, CancellationToken ct)
    {
        IdentityInput.Account(request.Username, request.Email, request.DisplayName, request.Password);
        var user = NewUser(Guid.NewGuid(), actor.TenantId, request.Username, request.Email, request.DisplayName, request.Password);
        user.MobileNumber = IdentityInput.Mobile(request.MobileNumber);
        var viewer = await db.Roles.SingleAsync(x => x.IsSystem && x.Name == "Viewer", ct);
        db.Users.Add(user); db.UserRoles.Add(new() { TenantId = actor.TenantId, UserId = user.Id, RoleId = viewer.Id });
        await SaveAsync(actor, "users.created", ct);
        return new(user.Id, user.Username, user.Email, user.DisplayName, user.Disabled, user.TwoFactorEnabled, user.MobileNumber);
    }

    public async Task DisableUserAsync(Guid id, TenantActor actor, CancellationToken ct)
    {
        await LockTenantAsync(actor, ct);
        var user = await RequireUserAsync(id, ct);
        if (await IsAdminAsync(id, ct) && await AdminCountAsync(ct) <= 1) throw new IdentityFailure(409, "The last TenantAdmin cannot be disabled.");
        user.Disabled = true; user.PermissionVersion++;
        await db.RefreshTokens.Where(x => x.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.GetUtcNow()), ct);
        await db.MfaChallenges.Where(x => x.UserId == id && x.ConsumedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.ConsumedAt, clock.GetUtcNow()), ct);
        await SaveAsync(actor, "users.disabled", ct);
    }

    public async Task UpdateUserAsync(Guid id, UserUpdateRequest request, TenantActor actor, CancellationToken ct)
    {
        if (!IdentityInput.NameValid(request.DisplayName)) throw new IdentityFailure(400, "Provide a display name.");
        var user = await RequireUserAsync(id, ct); user.DisplayName = request.DisplayName.Trim();
        if(request.MobileNumber is not null) user.MobileNumber = IdentityInput.Mobile(request.MobileNumber);
        await SaveAsync(actor, "users.updated", ct);
    }

    public async Task EnableUserAsync(Guid id, TenantActor actor, CancellationToken ct)
    {
        var user = await RequireUserAsync(id, ct); user.Disabled = false; user.FailedAttempts = 0; user.LockedUntil = null; user.PermissionVersion++;
        await SaveAsync(actor, "users.enabled", ct);
    }

    public async Task<object> CreateGroupAsync(NameRequest request, TenantActor actor, CancellationToken ct)
    {
        if (!IdentityInput.NameValid(request.Name)) throw new IdentityFailure(400, "Provide a group name.");
        var group = new Group { Id = Guid.NewGuid(), TenantId = actor.TenantId, Name = request.Name.Trim() };
        db.Groups.Add(group); await SaveAsync(actor, "groups.created", ct); return new { group.Id, group.Name };
    }

    public async Task<object> CreateRoleAsync(RoleRequest request, TenantActor actor, CancellationToken ct)
    {
        ValidateCustomRoleName(request.Name);
        ValidateGrant(request.Permissions, actor);
        var role = new Role { Id = Guid.NewGuid(), TenantId = actor.TenantId, Name = request.Name.Trim() };
        db.Roles.Add(role);
        db.RolePermissions.AddRange(request.Permissions.Distinct().Select(p => new RolePermission { TenantId = actor.TenantId, RoleId = role.Id, PermissionId = p }));
        await SaveAsync(actor, "roles.created", ct); return new { role.Id, role.Name, role.IsSystem };
    }

    public async Task UpdateRoleAsync(Guid id, RoleRequest request, TenantActor actor, CancellationToken ct)
    {
        var role = await db.Roles.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new IdentityFailure(404, "Role not found.");
        if (role.IsSystem) throw new IdentityFailure(409, "System role templates are read-only.");
        ValidateCustomRoleName(request.Name);
        ValidateGrant(request.Permissions, actor); role.Name = request.Name.Trim();
        await db.RolePermissions.Where(x => x.RoleId == id).ExecuteDeleteAsync(ct);
        db.RolePermissions.AddRange(request.Permissions.Distinct().Select(p => new RolePermission { TenantId = actor.TenantId, RoleId = id, PermissionId = p }));
        var groupIds = db.GroupRoles.Where(x => x.RoleId == id).Select(x => x.GroupId);
        var affected = db.UserRoles.Where(x => x.RoleId == id).Select(x => x.UserId).Union(db.UserGroups.Where(x => groupIds.Contains(x.GroupId)).Select(x => x.UserId));
        await BumpUsersAsync(affected, ct); await SaveAsync(actor, "roles.updated", ct);
    }

    public async Task AssignUserRolesAsync(Guid userId, IdsRequest request, TenantActor actor, CancellationToken ct)
    {
        CheckIds(request.Ids); await LockTenantAsync(actor, ct); await RequireUserAsync(userId, ct);
        var roles = await db.Roles.Where(x => request.Ids.Contains(x.Id)).ToArrayAsync(ct);
        if (roles.Length != request.Ids.Distinct().Count()) throw new IdentityFailure(404, "Role not found.");
        if (roles.Any(x => x.IsTenantAdmin) && !actor.IsTenantAdmin) throw new IdentityFailure(403, "Only TenantAdmin can assign the TenantAdmin role.");
        ValidateGrant(await db.RolePermissions.Where(x => request.Ids.Contains(x.RoleId)).Select(x => x.PermissionId).Distinct().ToArrayAsync(ct), actor);
        if (!roles.Any(x => x.IsTenantAdmin) && await IsAdminAsync(userId, ct) && await AdminCountAsync(ct) <= 1) throw new IdentityFailure(409, "The last TenantAdmin cannot be removed.");
        await db.UserRoles.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        db.UserRoles.AddRange(request.Ids.Distinct().Select(id => new UserRole { TenantId = actor.TenantId, UserId = userId, RoleId = id }));
        await BumpUsersAsync(db.Users.Where(x => x.Id == userId).Select(x => x.Id), ct); await SaveAsync(actor, "users.roles.assigned", ct);
    }

    public async Task AssignUserGroupsAsync(Guid userId, IdsRequest request, TenantActor actor, CancellationToken ct)
    {
        CheckIds(request.Ids); await RequireUserAsync(userId, ct);
        if (await db.Groups.CountAsync(x => request.Ids.Contains(x.Id), ct) != request.Ids.Distinct().Count()) throw new IdentityFailure(404, "Group not found.");
        var roleIds = db.GroupRoles.Where(x => request.Ids.Contains(x.GroupId)).Select(x => x.RoleId);
        var grants = await db.GroupPermissions.Where(x => request.Ids.Contains(x.GroupId)).Select(x => x.PermissionId)
            .Union(db.RolePermissions.Where(x => roleIds.Contains(x.RoleId)).Select(x => x.PermissionId)).ToArrayAsync(ct);
        ValidateGrant(grants, actor);
        await db.UserGroups.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        db.UserGroups.AddRange(request.Ids.Distinct().Select(id => new UserGroup { TenantId = actor.TenantId, UserId = userId, GroupId = id }));
        await BumpUsersAsync(db.Users.Where(x => x.Id == userId).Select(x => x.Id), ct); await SaveAsync(actor, "users.groups.assigned", ct);
    }

    public async Task AssignUserPermissionsAsync(Guid userId, PermissionsRequest request, TenantActor actor, CancellationToken ct)
    {
        await RequireUserAsync(userId, ct); ValidateGrant(request.Permissions, actor);
        await db.UserPermissions.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        db.UserPermissions.AddRange(request.Permissions.Distinct().Select(p => new UserPermission { TenantId = actor.TenantId, UserId = userId, PermissionId = p }));
        await BumpUsersAsync(db.Users.Where(x => x.Id == userId).Select(x => x.Id), ct); await SaveAsync(actor, "users.permissions.assigned", ct);
    }

    public async Task AssignGroupRolesAsync(Guid groupId, IdsRequest request, TenantActor actor, CancellationToken ct)
    {
        CheckIds(request.Ids); await RequireGroupAsync(groupId, ct);
        var roles = await db.Roles.Where(x => request.Ids.Contains(x.Id)).ToArrayAsync(ct);
        if (roles.Length != request.Ids.Distinct().Count()) throw new IdentityFailure(404, "Role not found.");
        if (roles.Any(x => x.IsTenantAdmin)) throw new IdentityFailure(400, "TenantAdmin is assigned directly to users, not to groups.");
        ValidateGrant(await db.RolePermissions.Where(x => request.Ids.Contains(x.RoleId)).Select(x => x.PermissionId).Distinct().ToArrayAsync(ct), actor);
        await db.GroupRoles.Where(x => x.GroupId == groupId).ExecuteDeleteAsync(ct);
        db.GroupRoles.AddRange(request.Ids.Distinct().Select(id => new GroupRole { TenantId = actor.TenantId, GroupId = groupId, RoleId = id }));
        await BumpUsersAsync(db.UserGroups.Where(x => x.GroupId == groupId).Select(x => x.UserId), ct); await SaveAsync(actor, "groups.roles.assigned", ct);
    }

    public async Task AssignGroupPermissionsAsync(Guid groupId, PermissionsRequest request, TenantActor actor, CancellationToken ct)
    {
        await RequireGroupAsync(groupId, ct); ValidateGrant(request.Permissions, actor);
        await db.GroupPermissions.Where(x => x.GroupId == groupId).ExecuteDeleteAsync(ct);
        db.GroupPermissions.AddRange(request.Permissions.Distinct().Select(p => new GroupPermission { TenantId = actor.TenantId, GroupId = groupId, PermissionId = p }));
        await BumpUsersAsync(db.UserGroups.Where(x => x.GroupId == groupId).Select(x => x.UserId), ct); await SaveAsync(actor, "groups.permissions.assigned", ct);
    }

    public async Task<IdentityUser> RequireUserAsync(Guid id, CancellationToken ct) =>
        await db.Users.FromSqlInterpolated($"SELECT * FROM identity.users WHERE id = {id} AND tenant_id = {db.TenantId} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw new IdentityFailure(404, "User not found.");

    private async Task RequireGroupAsync(Guid id, CancellationToken ct)
    {
        if (!await db.Groups.AnyAsync(x => x.Id == id, ct)) throw new IdentityFailure(404, "Group not found.");
    }

    public async Task<object[]> WorkspacesAsync(TenantActor actor, CancellationToken ct)
    {
        var memberIds = db.Members.Where(x => x.UserId == actor.UserId).Select(x => x.WorkspaceId);
        return await db.Workspaces.Where(x => actor.IsTenantAdmin || memberIds.Contains(x.Id)).OrderBy(x => x.Name)
            .Select(x => (object)new { x.Id, x.Name, x.CreatedAt }).ToArrayAsync(ct);
    }

    public async Task<object> WorkspaceAsync(Guid id, TenantActor actor, CancellationToken ct)
    {
        var memberIds = db.Members.Where(x => x.UserId == actor.UserId).Select(x => x.WorkspaceId);
        var workspace = await db.Workspaces.Where(x => x.Id == id && (actor.IsTenantAdmin || memberIds.Contains(x.Id)))
            .Select(x => new { x.Id, x.Name, x.CreatedAt }).SingleOrDefaultAsync(ct);
        return workspace ?? throw new IdentityFailure(404, "Workspace not found.");
    }

    public async Task<object> CreateWorkspaceAsync(NameRequest request, TenantActor actor, CancellationToken ct)
    {
        if (!IdentityInput.NameValid(request.Name)) throw new IdentityFailure(400, "Provide a workspace name.");
        var workspace = new Workspace { Id = Guid.NewGuid(), TenantId = actor.TenantId, Name = request.Name.Trim(), CreatedAt = clock.GetUtcNow() };
        db.Workspaces.Add(workspace); db.Members.Add(new() { TenantId = actor.TenantId, WorkspaceId = workspace.Id, UserId = actor.UserId });
        await SaveAsync(actor, "workspaces.created", ct); return new { workspace.Id, workspace.Name };
    }

    public async Task AssignMembersAsync(Guid workspaceId, IdsRequest request, TenantActor actor, CancellationToken ct)
    {
        CheckIds(request.Ids);
        await WorkspaceAsync(workspaceId, actor, ct);
        if (await db.Users.CountAsync(x => request.Ids.Contains(x.Id) && !x.Disabled, ct) != request.Ids.Distinct().Count()) throw new IdentityFailure(404, "User not found.");
        await db.Members.Where(x => x.WorkspaceId == workspaceId).ExecuteDeleteAsync(ct);
        db.Members.AddRange(request.Ids.Distinct().Select(id => new WorkspaceMember { TenantId = actor.TenantId, WorkspaceId = workspaceId, UserId = id }));
        await SaveAsync(actor, "workspaces.members.assigned", ct);
    }

    public async Task UpdateWorkspaceAsync(Guid id, NameRequest request, TenantActor actor, CancellationToken ct)
    {
        await WorkspaceAsync(id, actor, ct);
        if (!IdentityInput.NameValid(request.Name)) throw new IdentityFailure(400, "Provide a workspace name.");
        var workspace = await db.Workspaces.SingleAsync(x => x.Id == id, ct); workspace.Name = request.Name.Trim();
        await SaveAsync(actor, "workspaces.updated", ct);
    }

    private Task BumpUsersAsync(IQueryable<Guid> userIds, CancellationToken ct) => db.Users.Where(x => userIds.Contains(x.Id))
        .ExecuteUpdateAsync(s => s.SetProperty(x => x.PermissionVersion, x => x.PermissionVersion + 1), ct);
    private Task<bool> IsAdminAsync(Guid userId, CancellationToken ct) => db.UserRoles.AnyAsync(x => x.UserId == userId && db.Roles.Any(r => r.Id == x.RoleId && r.IsTenantAdmin), ct);
    private Task<int> AdminCountAsync(CancellationToken ct) => db.Users.Where(x => !x.Disabled && db.UserRoles.Any(ur => ur.UserId == x.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.IsTenantAdmin))).CountAsync(ct);
    private Task LockTenantAsync(TenantActor actor, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM identity.tenants WHERE id = {actor.TenantId} FOR UPDATE", ct);
    private static void CheckIds(Guid[]? ids)
    {
        if (ids is null || ids.Length > 200 || ids.Any(x => x == Guid.Empty)) throw new IdentityFailure(400, "Provide up to 200 valid IDs.");
    }
    private static void ValidateCustomRoleName(string name)
    {
        if (!IdentityInput.NameValid(name) || new[] { "SystemAdmin", "PlatformAdmin", "TenantAdmin", "Viewer" }.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase))
            throw new IdentityFailure(400, "Provide a custom role name that is not a reserved system role.");
    }
    private static void ValidateGrant(string[]? grants, TenantActor actor)
    {
        if (grants is null || grants.Length > 200 || grants.Any(p => !PermissionResolver.TenantPermissions.Contains(p) || !actor.Permissions.Contains(p))) throw new IdentityFailure(403, "You can only grant tenant permissions you hold.");
    }
    private async Task SaveAsync(TenantActor actor, string action, CancellationToken ct)
    {
        db.Audit(actor.TenantId, actor.UserId, action, clock.GetUtcNow()); await db.SaveChangesAsync(ct);
    }
}

