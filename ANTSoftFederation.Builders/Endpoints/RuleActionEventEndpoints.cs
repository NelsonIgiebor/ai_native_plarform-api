using System.Security.Claims;
using System.Text.Json;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Enums;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints;

public sealed class RuleActionEventEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    private static readonly string[] RuleActionTypes = ["notification.send", "workflow.start", "record.field.set", "event.audit", "event.publish"];

    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/applications/{applicationId:guid}/rule-action-events/failed", async (
            Guid applicationId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext metadata,
            CancellationToken token) =>
        {
            var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(app =>
                app.Id == applicationId && app.TenantId == tenantId && app.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();

            var rules = await metadata.Rules.AsNoTracking().Where(rule =>
                    rule.TenantId == tenantId && rule.ApplicationId == applicationId)
                .Select(rule => new { rule.Id, rule.Name }).ToListAsync(token);
            if (rules.Count == 0) return Results.Ok(Array.Empty<object>());
            var ruleNames = rules.ToDictionary(rule => rule.Id, rule => rule.Name);
            var candidates = await metadata.PlatformEvents.AsNoTracking().Where(evt =>
                    evt.TenantId == tenantId && evt.ApplicationId == applicationId && evt.RuleId != null &&
                    evt.Status == PlatformEventStatus.Failed &&
                    RuleActionTypes.Contains(evt.Type))
                .OrderByDescending(evt => evt.CreatedAt).Take(100)
                .Select(evt => new { evt.Id, evt.RuleId, evt.Type, evt.PayloadJson, evt.Attempts, evt.Error, evt.CreatedAt })
                .ToListAsync(token);

            var failed = candidates.Select(evt =>
            {
                if (evt.RuleId is not Guid ruleId || !ruleNames.ContainsKey(ruleId) ||
                    !TryReadRuleEvent(evt.PayloadJson, out var payloadRuleId, out var recordId) || payloadRuleId != ruleId)
                    return null;
                return new
                {
                    id = evt.Id,
                    type = evt.Type,
                    ruleId,
                    ruleName = ruleNames[ruleId],
                    recordId,
                    attempts = evt.Attempts,
                    failureCode = "processingFailed",
                    createdAt = evt.CreatedAt
                };
            }).Where(evt => evt is not null).Take(100).ToArray();
            return Results.Ok(failed);
        }).RequireAuthorization().WithTags("Rule action events");

        endpoints.MapPost("/applications/{applicationId:guid}/rule-action-events/{eventId:guid}/retry", async (
            Guid applicationId, Guid eventId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext metadata,
            PlatformEventQueue queue, CancellationToken token) =>
        {
            var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(app =>
                app.Id == applicationId && app.TenantId == tenantId && app.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();

            var ruleIds = await metadata.Rules.AsNoTracking().Where(rule =>
                    rule.TenantId == tenantId && rule.ApplicationId == applicationId)
                .Select(rule => rule.Id).ToArrayAsync(token);
            if (ruleIds.Length == 0) return Results.NotFound();
            var evt = await metadata.PlatformEvents.SingleOrDefaultAsync(value =>
                value.Id == eventId && value.TenantId == tenantId && value.ApplicationId == applicationId &&
                value.RuleId != null, token);
            if (evt is null || !RuleActionTypes.Contains(evt.Type) || !evt.RuleId.HasValue ||
                !ruleIds.Contains(evt.RuleId.Value) ||
                !TryReadRuleEvent(evt.PayloadJson, out var ruleId, out _) || ruleId != evt.RuleId.Value)
                return Results.NotFound();
            if (evt.Status != PlatformEventStatus.Failed) return Results.Conflict();

            var previousAttempts = evt.Attempts;
            evt.Status = PlatformEventStatus.Queued;
            evt.Attempts = 0;
            evt.Error = null;
            evt.ProcessedAt = null;
            evt.UpdatedAt = DateTimeOffset.UtcNow;
            metadata.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = tenantId,
                EventType = "rule.action.retry-requested",
                ResourceType = "PlatformEvent",
                ResourceId = evt.Id,
                ActorId = ApplicationEditingPolicy.UserId(user),
                DataJson = JsonSerializer.Serialize(new { applicationId, ruleId, previousAttempts })
            });
            await metadata.SaveChangesAsync(token);
            await queue.Enqueue(new PlatformEvent(evt.Id, evt.TenantId, evt.Type, evt.PayloadJson, evt.CreatedAt), token);
            return Results.Accepted();
        }).RequireAuthorization().WithTags("Rule action events");
    }

    private static bool TryReadRuleEvent(string payloadJson, out Guid ruleId, out Guid? recordId)
    {
        ruleId = Guid.Empty;
        recordId = null;
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            var root = payload.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ruleId", out var ruleNode) ||
                !Guid.TryParse(ruleNode.ToString(), out ruleId)) return false;
            if (!root.TryGetProperty("recordId", out var recordNode) || recordNode.ValueKind == JsonValueKind.Null)
                return true;
            if (!Guid.TryParse(recordNode.ToString(), out var parsedRecordId)) return false;
            recordId = parsedRecordId;
            return true;
        }
        catch (JsonException) { return false; }
    }
}
