using System.Security.Claims;
using UppaFederation.Builders.Data.Domain;

namespace UppaFederation.Builders.Endpoints;

public sealed class ScheduledJobRunsEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/scheduled-job-runs", async (Guid? tenantId, Guid? applicationId, string? status, string? search,
            int? page, int? pageSize, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            var systemAdmin = BuilderRoleNames.IsSystemAdmin(user);
            if (!systemAdmin && !BuilderRoleNames.IsTenantAdmin(user)) return Results.Forbid();

            var query = db.ScheduledJobRuns.AsNoTracking();
            if (systemAdmin)
            {
                if (tenantId is { } selectedTenant && selectedTenant != Guid.Empty)
                    query = query.Where(run => run.TenantId == selectedTenant);
            }
            else
            {
                var claim = user.FindFirstValue("tenant_id") ?? user.FindFirstValue("tenantId") ??
                    user.FindFirstValue("company_id") ?? user.FindFirstValue("companyId");
                if (!Guid.TryParse(claim, out var callerTenantId) || callerTenantId == Guid.Empty) return Results.Forbid();
                query = query.Where(run => run.TenantId == callerTenantId);
            }

            if (applicationId is { } app && app != Guid.Empty) query = query.Where(run => run.ApplicationId == app);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                if (term.Length > 120) return Results.BadRequest("Search text must be 120 characters or fewer.");
                query = query.Where(run => run.JobName.Contains(term) || run.ApplicationName.Contains(term) ||
                    run.ActionType.Contains(term) || run.TenantName.Contains(term));
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalizedStatus = status.Trim();
                if (!new[] { "Running", "Succeeded", "Failed", "Interrupted" }.Contains(normalizedStatus, StringComparer.OrdinalIgnoreCase))
                    return Results.BadRequest("Choose a valid run status.");
                query = query.Where(run => run.Status == normalizedStatus);
            }

            var currentPage = Math.Clamp(page ?? 1, 1, 100_000);
            var currentPageSize = Math.Clamp(pageSize ?? 25, 10, 100);
            var totalCount = await query.CountAsync(token);
            var items = await query.OrderByDescending(run => run.StartedAt).ThenByDescending(run => run.Id)
                .Skip((currentPage - 1) * currentPageSize).Take(currentPageSize)
                .Select(run => new ScheduledJobRunDto(run.Id, run.TenantId, run.TenantName, run.ApplicationId,
                    run.ApplicationName, run.JobId, run.JobName, run.ActionType, run.Status, run.StartedAt,
                    run.CompletedAt, run.AttemptCount, run.ErrorSummary))
                .ToListAsync(token);
            return Results.Ok(new ScheduledJobRunsPage(items, currentPage, currentPageSize, totalCount));
        }).RequireAuthorization().WithTags("Scheduled Job Runs").WithName("ListScheduledJobRuns");
    }
}

public sealed record ScheduledJobRunDto(Guid Id, Guid TenantId, string TenantName, Guid ApplicationId,
    string ApplicationName, Guid JobId, string JobName, string ActionType, string Status,
    DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, int AttemptCount, string? ErrorSummary);

public sealed record ScheduledJobRunsPage(IReadOnlyList<ScheduledJobRunDto> Items, int Page, int PageSize, int TotalCount);
