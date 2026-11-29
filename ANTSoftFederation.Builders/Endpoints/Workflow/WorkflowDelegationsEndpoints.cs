using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints.Workflow;

public sealed class WorkflowDelegationsEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/applications/{applicationId:guid}/workflow-delegations")
            .RequireAuthorization().WithTags("Workflow delegations");

        group.MapGet("", async (Guid applicationId, Guid tenantId, BuilderDbContext db,
            IHttpContextAccessor accessor, CancellationToken token) =>
        {
            var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
            var application = await db.Applications.SingleOrDefaultAsync(
                x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();

            var members = await db.ApplicationMemberships.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.IsActive &&
                    x.RecordState == SorteFederation.GlobalEnums.RecordState.Active && x.User.IsActive &&
                    x.User.DisabledAt == null && x.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .OrderBy(x => x.User.DisplayName)
                .Select(x => new WorkflowDelegationMember(x.UserId, x.User.DisplayName, x.User.Email))
                .ToListAsync(token);
            var roles = await db.ApplicationRoles.AsNoTracking()
                .Where(role => role.TenantId == tenantId && role.IsActive &&
                    role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    (db.ApplicationMemberships.Any(membership => membership.TenantId == tenantId &&
                         membership.ApplicationId == applicationId && membership.IsActive &&
                         membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                         membership.Role.ToLower() == role.Key.ToLower() && membership.User.IsActive &&
                         membership.User.DisabledAt == null && membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active) ||
                     db.GroupRoleAssignments.Any(assignment => assignment.TenantId == tenantId &&
                         assignment.ApplicationId == applicationId && assignment.RoleId == role.Id && assignment.IsActive &&
                         assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active && assignment.Group.IsActive &&
                         assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                         db.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                             member.GroupId == assignment.GroupId && member.IsActive &&
                             member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.IsActive &&
                             member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))))
                .Select(role => role.Key).Distinct().OrderBy(role => role).ToListAsync(token);
            var delegations = await db.WorkflowDelegations.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId &&
                    x.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .OrderByDescending(x => x.StartsAt)
                .Select(x => new WorkflowDelegationItem(x.Id, x.DelegatorUserId, x.DelegatorRole, x.DelegateUserId,
                    x.StartsAt, x.EndsAt, x.Reason, x.IsActive))
                .ToListAsync(token);
            var names = members.ToDictionary(x => x.UserId, x => x.DisplayName);
            return Results.Ok(new WorkflowDelegationList(members, roles, delegations.Select(item => item with
            {
                DelegatorName = item.DelegatorUserId is { } delegatorId ? names.GetValueOrDefault(delegatorId) : item.DelegatorRole,
                DelegateName = names.GetValueOrDefault(item.DelegateUserId)
            }).ToList()));
        });

        group.MapPost("", async (Guid applicationId, Guid tenantId, SaveWorkflowDelegationRequest request,
            BuilderDbContext db, IHttpContextAccessor accessor, AuditService audit, CancellationToken token) =>
        {
            var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
            var application = await db.Applications.SingleOrDefaultAsync(
                x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();
            var role = request.DelegatorRole?.Trim();
            var roleLooksLikeUserId = !string.IsNullOrWhiteSpace(role) && Guid.TryParse(role, out _);
            if ((request.DelegatorUserId is null) == string.IsNullOrWhiteSpace(role) ||
                request.DelegatorUserId == Guid.Empty || request.DelegateUserId == Guid.Empty ||
                request.DelegatorUserId == request.DelegateUserId || role?.Length > 120 || roleLooksLikeUserId || request.EndsAt <= request.StartsAt ||
                (request.Reason?.Length ?? 0) > 500)
                return Results.BadRequest(new { error = "Choose one user or role to cover, an active delegate, a valid date range, and a reason of at most 500 characters." });

            var activeUsers = await db.ApplicationMemberships.AsNoTracking().Where(x => x.TenantId == tenantId &&
                x.ApplicationId == applicationId && x.IsActive && x.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                x.User.IsActive && x.User.DisabledAt == null && x.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .Select(x => x.UserId).ToListAsync(token);
            if (!activeUsers.Contains(request.DelegateUserId) ||
                request.DelegatorUserId is { } delegator && !activeUsers.Contains(delegator))
                return Results.BadRequest(new { error = "The delegate and any user being covered must have active membership in this application." });
            if (!string.IsNullOrWhiteSpace(role) && !await db.ApplicationRoles.AsNoTracking().AnyAsync(appRole =>
                    appRole.TenantId == tenantId && appRole.IsActive && appRole.Key.ToLower() == role.ToLower() &&
                    appRole.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    (db.ApplicationMemberships.Any(membership => membership.TenantId == tenantId &&
                         membership.ApplicationId == applicationId && membership.IsActive &&
                         membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                         membership.Role.ToLower() == appRole.Key.ToLower() && membership.User.IsActive &&
                         membership.User.DisabledAt == null && membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active) ||
                     db.GroupRoleAssignments.Any(assignment => assignment.TenantId == tenantId &&
                         assignment.ApplicationId == applicationId && assignment.RoleId == appRole.Id && assignment.IsActive &&
                         assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active && assignment.Group.IsActive &&
                         assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                         db.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                             member.GroupId == assignment.GroupId && member.IsActive &&
                             member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.IsActive &&
                             member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))), token))
                return Results.BadRequest(new { error = "The selected role is not assigned to an active application member." });

            var overlaps = await db.WorkflowDelegations.AnyAsync(x => x.TenantId == tenantId &&
                x.ApplicationId == applicationId && x.DelegatorUserId == request.DelegatorUserId && x.DelegatorRole == role && x.IsActive &&
                x.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                x.StartsAt < request.EndsAt && x.EndsAt > request.StartsAt, token);
            if (overlaps) return Results.Conflict(new { error = "This user already has a delegation that overlaps the selected dates." });

            var row = new BuilderWorkflowDelegation
            {
                TenantId = tenantId,
                ApplicationId = applicationId,
                DelegatorUserId = request.DelegatorUserId,
                DelegatorRole = role,
                DelegateUserId = request.DelegateUserId,
                StartsAt = request.StartsAt,
                EndsAt = request.EndsAt,
                Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim()
            };
            db.WorkflowDelegations.Add(row);
            await db.SaveChangesAsync(token);
            await audit.Record(new CreateAuditEventRequest(tenantId, "workflow.delegation.created", "workflow-delegation",
                row.Id, System.Text.Json.JsonSerializer.Serialize(new { applicationId, row.DelegatorUserId, row.DelegatorRole, row.DelegateUserId, row.StartsAt, row.EndsAt })),
                user, accessor.HttpContext?.TraceIdentifier, token);
            return Results.Ok(new WorkflowDelegationItem(row.Id, row.DelegatorUserId, row.DelegatorRole, row.DelegateUserId,
                row.StartsAt, row.EndsAt, row.Reason, row.IsActive));
        });

        group.MapDelete("/{delegationId:guid}", async (Guid applicationId, Guid delegationId, Guid tenantId,
            BuilderDbContext db, IHttpContextAccessor accessor, AuditService audit, CancellationToken token) =>
        {
            var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
            var application = await db.Applications.SingleOrDefaultAsync(
                x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();
            var row = await db.WorkflowDelegations.SingleOrDefaultAsync(x => x.Id == delegationId &&
                x.ApplicationId == applicationId && x.TenantId == tenantId, token);
            if (row is null) return Results.NotFound();
            if (!row.IsActive) return Results.NoContent();
            row.IsActive = false;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(token);
            await audit.Record(new CreateAuditEventRequest(tenantId, "workflow.delegation.deactivated", "workflow-delegation",
                row.Id, System.Text.Json.JsonSerializer.Serialize(new { applicationId, row.DelegatorUserId, row.DelegatorRole, row.DelegateUserId })),
                user, accessor.HttpContext?.TraceIdentifier, token);
            return Results.NoContent();
        });
    }

    public sealed record WorkflowDelegationMember(Guid UserId, string DisplayName, string Email);
    public sealed record WorkflowDelegationItem(Guid Id, Guid? DelegatorUserId, string? DelegatorRole, Guid DelegateUserId,
        DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? Reason, bool IsActive,
        string? DelegatorName = null, string? DelegateName = null);
    public sealed record WorkflowDelegationList(IReadOnlyList<WorkflowDelegationMember> Members, IReadOnlyList<string> Roles,
        IReadOnlyList<WorkflowDelegationItem> Delegations);
    public sealed record SaveWorkflowDelegationRequest(Guid? DelegatorUserId, string? DelegatorRole, Guid DelegateUserId,
        DateTimeOffset StartsAt, DateTimeOffset EndsAt, string? Reason);
}
