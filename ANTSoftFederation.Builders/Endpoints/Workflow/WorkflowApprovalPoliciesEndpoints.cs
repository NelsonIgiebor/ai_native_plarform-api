using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Entities;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints.Workflow;

public sealed class WorkflowApprovalPoliciesEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/applications/{applicationId:guid}/workflow-approval-policies")
            .RequireAuthorization().WithTags("Workflow approval policies");
        group.MapGet("", async (Guid applicationId, Guid tenantId, BuilderDbContext db, IHttpContextAccessor accessor, CancellationToken token) =>
        {
            var app = await db.Applications.SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var rows = await db.WorkflowApprovalPolicies.AsNoTracking()
                .Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId && x.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .OrderBy(x => x.Name).ToListAsync(token);
            return Results.Ok(rows.Select(ToResponse));
        });
        group.MapPost("", async (Guid applicationId, Guid tenantId, SaveWorkflowApprovalPolicyRequest request, BuilderDbContext db, IHttpContextAccessor accessor, CancellationToken token) =>
        {
            if (!await CanEdit(db, applicationId, tenantId, token)) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), await db.Applications.SingleAsync(x => x.Id == applicationId && x.TenantId == tenantId, token))) return Results.Forbid();
            var validation = Validate(request);
            if (validation is not null) return Results.BadRequest(new { error = validation });
            var invalidAssignee = await FindInvalidAssigneeAsync(db, tenantId, applicationId,
                request.Steps.SelectMany(step => Assignees(step.AssignedTo).Concat(Assignees(step.EscalateTo)))
                    .Where(value => !WorkflowGraphInterpreter.IsDynamicAssigneeReference(value)), token);
            if (invalidAssignee is not null)
                return Results.BadRequest(new { error = $"'{invalidAssignee}' is not an active user or role with an active member in this application." });
            var key = request.Key.Trim().ToLowerInvariant();
            var row = await db.WorkflowApprovalPolicies.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.Key == key, token);
            var created = row is null;
            if (row is not null && request.ExpectedVersion != row.Version)
                return Results.Conflict(new { error = "This approval policy changed after it was loaded. Reload it before saving your changes." });
            if (row is null) { row = new BuilderWorkflowApprovalPolicy { TenantId = tenantId, ApplicationId = applicationId, Key = key, Name = request.Name.Trim() }; db.WorkflowApprovalPolicies.Add(row); }
            else
            {
                row.Name = request.Name.Trim();
                row.Version++;
                row.UpdatedAt = DateTimeOffset.UtcNow;
            }
            row.StepsJson = JsonSerializer.Serialize(request.Steps);
            var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
            db.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = tenantId,
                EventType = created ? "workflow.approval-policy.created" : "workflow.approval-policy.updated",
                ResourceType = "workflow-approval-policy",
                ResourceId = row.Id,
                ActorId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name,
                DataJson = JsonSerializer.Serialize(new { row.Key, row.Name, levelCount = request.Steps.Count })
            });
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { error = "This approval policy changed while you were editing it. Reload it and apply your changes again." });
            }
            catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException
                { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return Results.Conflict(new { error = "An approval policy with this key already exists in this application. Reload the policy list before saving again." });
            }
            return Results.Ok(ToResponse(row));
        });
        group.MapDelete("/{policyId:guid}", async (Guid applicationId, Guid policyId, Guid tenantId, BuilderDbContext db, IHttpContextAccessor accessor, CancellationToken token) =>
        {
            var app = await db.Applications.SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var row = await db.WorkflowApprovalPolicies.SingleOrDefaultAsync(x => x.Id == policyId && x.ApplicationId == applicationId && x.TenantId == tenantId, token);
            if (row is null) return Results.NotFound();
            var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
            db.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = tenantId,
                EventType = "workflow.approval-policy.deleted",
                ResourceType = "workflow-approval-policy",
                ResourceId = row.Id,
                ActorId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name,
                DataJson = JsonSerializer.Serialize(new { row.Key, row.Name })
            });
            db.WorkflowApprovalPolicies.Remove(row);
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { error = "This approval policy changed while you were deleting it. Refresh the list and try again." });
            }
            return Results.NoContent();
        });
    }

    private static async Task<bool> CanEdit(BuilderDbContext db, Guid applicationId, Guid tenantId, CancellationToken token) =>
        await db.Applications.AnyAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);

    private static object ToResponse(BuilderWorkflowApprovalPolicy row) => new
    {
        id = row.Id, tenantId = row.TenantId, applicationId = row.ApplicationId, key = row.Key,
        name = row.Name, steps = JsonSerializer.Deserialize<List<ApprovalLevel>>(row.StepsJson) ?? [],
        updatedAt = row.UpdatedAt, version = row.Version
    };

    private static string? Validate(SaveWorkflowApprovalPolicyRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Key) || request.Key.Length > 120) return "Policy key is required and must be at most 120 characters.";
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 160) return "Policy name is required and must be at most 160 characters.";
        if (request.Steps is null || request.Steps.Count is < 1 or > 20) return "An approval policy must contain between 1 and 20 levels.";
        if (request.Steps.Any(x => string.IsNullOrWhiteSpace(x.Name) || string.IsNullOrWhiteSpace(x.AssignedTo) || x.Name.Length > 160 || x.AssignedTo.Length > 200 || !ValidAssignees(x.AssignedTo) || x.DueHours is < 1 or > 2160 || x.EscalationHours is < 1 or > 2160 || (x.EscalateTo?.Length ?? 0) > 200 || (!string.IsNullOrWhiteSpace(x.EscalateTo) && !ValidAssignees(x.EscalateTo)) || x.Mode is not ("all" or "any") ||
            ((x.EscalationHours is null) != string.IsNullOrWhiteSpace(x.EscalateTo)) || (x.DueHours is not null && x.EscalationHours is not null && x.EscalationHours >= x.DueHours)))
            return "Each approval level needs valid assignees and decision mode. Escalation requires a target and must happen before the due time.";
        return null;
    }

    private static bool ValidAssignees(string value)
    {
        var assignees = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return assignees.Length is > 0 and <= 20 && assignees.All(x => x.Length <= 200 &&
            (WorkflowGraphInterpreter.IsDynamicAssigneeReference(x) || !x.Contains('{') && !x.Contains('}'))) &&
            assignees.Distinct(StringComparer.OrdinalIgnoreCase).Count() == assignees.Length;
    }

    private static IEnumerable<string> Assignees(string? value) =>
        (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static async Task<string?> FindInvalidAssigneeAsync(BuilderDbContext db, Guid tenantId,
        Guid applicationId, IEnumerable<string> values, CancellationToken token)
    {
        var assignees = values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var userIds = assignees.Select(value => Guid.TryParse(value, out var id) ? (Guid?)id : null)
            .Where(id => id.HasValue).Select(id => id!.Value).ToArray();
        var roleKeys = assignees.Where(value => !Guid.TryParse(value, out _))
            .Select(value => value.ToLowerInvariant()).ToArray();
        var validUserIds = userIds.Length == 0 ? new HashSet<Guid>() : await db.ApplicationMemberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
                userIds.Contains(membership.UserId) && membership.IsActive &&
                membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                membership.User.IsActive && membership.User.DisabledAt == null &&
                membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
            .Select(membership => membership.UserId).ToHashSetAsync(token);
        var validRoleKeys = roleKeys.Length == 0 ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) :
            await db.ApplicationRoles.AsNoTracking().Where(role => role.TenantId == tenantId &&
                roleKeys.Contains(role.Key.ToLower()) && role.IsActive &&
                role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                (db.ApplicationMemberships.Any(membership => membership.TenantId == tenantId &&
                     membership.ApplicationId == applicationId && membership.IsActive &&
                     membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                     membership.Role.ToLower() == role.Key.ToLower() && membership.User.IsActive &&
                     membership.User.DisabledAt == null &&
                     membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active) ||
                 db.GroupRoleAssignments.Any(assignment => assignment.TenantId == tenantId &&
                     assignment.ApplicationId == applicationId && assignment.RoleId == role.Id &&
                     assignment.IsActive && assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                     assignment.Group.IsActive && assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                     db.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                         member.GroupId == assignment.GroupId && member.IsActive &&
                         member.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                         member.User.IsActive && member.User.DisabledAt == null &&
                         member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))))
                .Select(role => role.Key.ToLower()).ToHashSetAsync(token);

        return assignees.FirstOrDefault(value => Guid.TryParse(value, out var userId)
            ? !validUserIds.Contains(userId)
            : !validRoleKeys.Contains(value));
    }

    public sealed record SaveWorkflowApprovalPolicyRequest(string Key, string Name, List<ApprovalLevel> Steps,
        int? ExpectedVersion = null);
    public sealed record ApprovalLevel(string Name, string AssignedTo, int? DueHours = null, int? EscalationHours = null, string? EscalateTo = null, bool PreventRequesterApproval = true, string Mode = "all");
}
