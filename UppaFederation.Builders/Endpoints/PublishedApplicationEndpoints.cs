namespace UppaFederation.Builders.Endpoints;

using UppaFederation.GlobalEnums;

public sealed class PublishedApplicationEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/applications/{applicationId:guid}/published", async (
            Guid applicationId,
            Guid tenantId,
            ClaimsPrincipal user,
            BuilderDbContext db,
            BuilderAuthorizationService authorization,
            CancellationToken token) =>
        {
            var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (app is null || app.Status != Data.Enums.DefinitionStatus.Published || app.RecordState != RecordState.Active) return Results.NotFound();
            if (!PublishedApplicationRuntimeAuthorization.MatchesApplication(user, tenantId, applicationId)) return Results.Forbid();

            var version = await db.ApplicationVersions.AsNoTracking().SingleOrDefaultAsync(x => x.ApplicationId == applicationId
                && x.TenantId == tenantId && x.VersionNumber == app.PublishedVersion && x.State == Data.Enums.GovernanceState.Published, token);

            if (version is null) return Results.NotFound();

            using var bundle = JsonDocument.Parse(version.SnapshotJson);
            // Check every object before returning an immutable runtime definition; never return draft metadata.
            foreach (var obj in bundle.RootElement.GetProperty("Objects").EnumerateArray())
                await authorization.EnsureObjectAccess(tenantId, obj.GetProperty("Id").GetGuid(), "read", user, token);
            return Results.Content(version.SnapshotJson, "application/json");
        }).RequireAuthorization(PublishedApplicationRuntimeAuthorization.Policy).WithTags("Application Runtime").WithName("GetPublishedBuilderApplication");

        endpoints.MapGet("/applications/{applicationId:guid}/published-menus", async (
            Guid applicationId,
            Guid tenantId,
            ClaimsPrincipal user,
            BuilderDbContext db,
            BuilderAuthorizationService authorization,
            CancellationToken token) =>
        {
            if (!PublishedApplicationRuntimeAuthorization.MatchesApplication(user, tenantId, applicationId)) return Results.Forbid();
            var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId &&
                x.TenantId == tenantId && x.Status == Data.Enums.DefinitionStatus.Published &&
                x.RecordState == RecordState.Active, token);
            if (app is null) return Results.NotFound();
            var snapshot = await db.ApplicationVersions.AsNoTracking().Where(x => x.ApplicationId == applicationId &&
                    x.TenantId == tenantId && x.VersionNumber == app.PublishedVersion &&
                    x.State == Data.Enums.GovernanceState.Published)
                .Select(x => x.SnapshotJson).SingleOrDefaultAsync(token);
            if (snapshot is null) return Results.NotFound();

            using var document = JsonDocument.Parse(snapshot);
            if (!document.RootElement.TryGetProperty("Menus", out var menus) || menus.ValueKind != JsonValueKind.Array)
                return Results.Ok(Array.Empty<object>());
            var authorizedMenus = new List<object>();
            foreach (var menu in menus.EnumerateArray())
            {
                var visible = menu.TryGetProperty("Visible", out var visibleNode) && visibleNode.ValueKind == JsonValueKind.True;
                if (!visible) continue;
                var permissionKey = menu.TryGetProperty("PermissionKey", out var permissionNode) && permissionNode.ValueKind == JsonValueKind.String
                    ? permissionNode.GetString() : null;
                if (!string.IsNullOrWhiteSpace(permissionKey) &&
                    !await authorization.HasMenuPermission(tenantId, applicationId, permissionKey, user, token)) continue;
                authorizedMenus.Add(new
                {
                    Id = menu.GetProperty("Id").GetGuid(),
                    ParentId = menu.GetProperty("ParentId").ValueKind == JsonValueKind.Null ? (Guid?)null : menu.GetProperty("ParentId").GetGuid(),
                    ModuleId = menu.GetProperty("ModuleId").ValueKind == JsonValueKind.Null ? (Guid?)null : menu.GetProperty("ModuleId").GetGuid(),
                    Key = menu.GetProperty("Key").GetString(),
                    Label = menu.GetProperty("Label").GetString(),
                    Route = menu.GetProperty("Route").GetString(),
                    Icon = menu.GetProperty("Icon").GetString(),
                    SortOrder = menu.GetProperty("SortOrder").GetInt32(),
                    Visible = true,
                    PermissionKey = permissionKey
                });
            }
            return Results.Ok(authorizedMenus);
        }).RequireAuthorization(PublishedApplicationRuntimeAuthorization.Policy).WithTags("Application Runtime").WithName("GetPublishedBuilderApplicationMenus");

        endpoints.MapGet("/applications/{applicationId:guid}/user-options", async (
            Guid applicationId,
            Guid tenantId,
            ClaimsPrincipal user,
            BuilderDbContext db,
            CancellationToken token) =>
        {
            if (!PublishedApplicationRuntimeAuthorization.MatchesApplication(user, tenantId, applicationId)) return Results.Forbid();
            var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId &&
                x.TenantId == tenantId && x.Status == Data.Enums.DefinitionStatus.Published &&
                x.RecordState == RecordState.Active, token);
            if (app is null) return Results.NotFound();

            if (user.HasClaim("builder_user", "true"))
            {
                if (!Guid.TryParse(user.FindFirstValue("tenant_id"), out var tokenTenantId) || tokenTenantId != tenantId ||
                    !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub"), out var callerId))
                    return Results.Forbid();

                var callerHasAccess = await db.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking().AnyAsync(membership =>
                    membership.TenantId == tenantId && membership.ApplicationId == applicationId && membership.UserId == callerId &&
                    membership.IsActive && membership.RecordState == RecordState.Active && membership.User.IsActive &&
                    membership.User.DisabledAt == null && membership.User.RecordState == RecordState.Active, token) ||
                    await db.UserGroupMemberships.IgnoreQueryFilters().AsNoTracking().AnyAsync(member =>
                        member.TenantId == tenantId && member.UserId == callerId && member.IsActive &&
                        member.RecordState == RecordState.Active && member.User.IsActive && member.User.DisabledAt == null &&
                        member.User.RecordState == RecordState.Active && member.Group.IsActive &&
                        member.Group.RecordState == RecordState.Active &&
                        db.GroupRoleAssignments.IgnoreQueryFilters().Any(assignment => assignment.TenantId == tenantId &&
                            assignment.ApplicationId == applicationId && assignment.GroupId == member.GroupId &&
                            assignment.IsActive && assignment.RecordState == RecordState.Active &&
                            assignment.Role.IsActive && assignment.Role.RecordState == RecordState.Active), token);
                if (!callerHasAccess) return Results.Forbid();
            }
            else if (!ApplicationEditingPolicy.CanEdit(user, app)) return Results.Forbid();

            var options = await db.ApplicationUsers.IgnoreQueryFilters().AsNoTracking()
                .Where(candidate => candidate.TenantId == tenantId && candidate.IsActive && candidate.DisabledAt == null &&
                    candidate.RecordState == RecordState.Active &&
                    (db.ApplicationMemberships.IgnoreQueryFilters().Any(membership => membership.TenantId == tenantId &&
                        membership.ApplicationId == applicationId && membership.UserId == candidate.Id && membership.IsActive &&
                        membership.RecordState == RecordState.Active) ||
                     db.UserGroupMemberships.IgnoreQueryFilters().Any(member => member.TenantId == tenantId &&
                        member.UserId == candidate.Id && member.IsActive && member.RecordState == RecordState.Active &&
                        member.Group.IsActive && member.Group.RecordState == RecordState.Active &&
                        db.GroupRoleAssignments.IgnoreQueryFilters().Any(assignment => assignment.TenantId == tenantId &&
                            assignment.ApplicationId == applicationId && assignment.GroupId == member.GroupId &&
                            assignment.IsActive && assignment.RecordState == RecordState.Active &&
                            assignment.Role.IsActive && assignment.Role.RecordState == RecordState.Active))))
                .OrderBy(candidate => candidate.DisplayName)
                .Select(candidate => new { value = candidate.Id, label = candidate.DisplayName })
                .ToListAsync(token);
            return Results.Ok(options);
        }).RequireAuthorization(PublishedApplicationRuntimeAuthorization.Policy).WithTags("Application Runtime").WithName("GetPublishedBuilderApplicationUserOptions");
    }
}
