using System.Security.Claims;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Enums;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints;

public sealed class RuleTriggerOutboxEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/applications/{applicationId:guid}/rule-trigger-events/failed", async (
            Guid applicationId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext metadata,
            TenantRuntimeContextFactory runtimeFactory, CancellationToken token) =>
        {
            var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(app =>
                app.Id == applicationId && app.TenantId == tenantId && app.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();
            var objectIds = await metadata.Objects.AsNoTracking().Where(item =>
                    item.TenantId == tenantId && item.ApplicationId == applicationId)
                .Select(item => item.Id).ToArrayAsync(token);
            await using var runtime = await runtimeFactory.CreateAsync(tenantId, token);
            var failed = await runtime.RuleTriggerOutbox.AsNoTracking().Where(item =>
                    objectIds.Contains(item.ObjectId) && item.Status == WorkflowActionStatus.Failed)
                .OrderByDescending(item => item.CreatedAt).Take(100)
                .Select(item => new
                {
                    id = item.Id,
                    objectId = item.ObjectId,
                    recordId = item.RecordId,
                    eventName = item.EventName,
                    recordVersion = item.RecordVersion,
                    attempts = item.Attempts,
                    failureCode = "processingFailed",
                    createdAt = item.CreatedAt
                }).ToListAsync(token);
            return Results.Ok(failed);
        }).RequireAuthorization().WithTags("Rule trigger events");

        endpoints.MapPost("/applications/{applicationId:guid}/rule-trigger-events/{eventId:guid}/retry", async (
            Guid applicationId, Guid eventId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext metadata,
            TenantRuntimeContextFactory runtimeFactory, CancellationToken token) =>
        {
            var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(app =>
                app.Id == applicationId && app.TenantId == tenantId && app.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();
            var objectIds = await metadata.Objects.AsNoTracking().Where(item =>
                    item.TenantId == tenantId && item.ApplicationId == applicationId)
                .Select(item => item.Id).ToArrayAsync(token);
            await using var runtime = await runtimeFactory.CreateAsync(tenantId, token);
            var trigger = await runtime.RuleTriggerOutbox.SingleOrDefaultAsync(item => item.Id == eventId &&
                item.TenantId == tenantId && objectIds.Contains(item.ObjectId), token);
            if (trigger is null) return Results.NotFound();
            if (trigger.Status != WorkflowActionStatus.Failed) return Results.Conflict();
            trigger.Status = WorkflowActionStatus.Pending;
            trigger.Attempts = 0;
            trigger.RetryAt = null;
            trigger.ProcessedAt = null;
            trigger.LastError = null;
            trigger.LeaseId = null;
            trigger.LeaseAt = null;
            trigger.UpdatedAt = DateTimeOffset.UtcNow;
            await runtime.SaveChangesAsync(token);
            metadata.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = tenantId,
                EventType = "rule.trigger.retry-requested",
                ResourceType = "RuleTriggerOutbox",
                ResourceId = eventId,
                ActorId = ApplicationEditingPolicy.UserId(user),
                DataJson = System.Text.Json.JsonSerializer.Serialize(new { applicationId })
            });
            await metadata.SaveChangesAsync(token);
            return Results.Accepted();
        }).RequireAuthorization().WithTags("Rule trigger events");
    }
}
