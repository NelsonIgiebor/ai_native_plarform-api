using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Enums;
using SorteFederation.Builders.Services;
namespace SorteFederation.Builders.Endpoints;
public sealed class PlatformEventsEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapPlatformEventsEndpoints(endpoints);

    public static IEndpointRouteBuilder MapPlatformEventsEndpoints(IEndpointRouteBuilder e)
    {
        e.MapPost("/platform-events", async (PublishPlatformEventRequest r, ClaimsPrincipal user, BuilderDbContext db, PlatformEventQueue q, CancellationToken t) =>
        {
            if (!CanOperate(user)) return Results.Forbid();
            if (r.Type is not ("event.audit" or "event.publish"))
                return Results.BadRequest(new { error = "Only audit events may be submitted through this endpoint." });
            if (string.IsNullOrWhiteSpace(r.PayloadJson) || r.PayloadJson.Length > 32_000)
                return Results.BadRequest(new { error = "Event payload is required and must not exceed 32 KB." });
            try
            {
                using var payload = System.Text.Json.JsonDocument.Parse(r.PayloadJson);
                if (payload.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                    return Results.BadRequest(new { error = "Event payload must be a JSON object." });
            }
            catch (System.Text.Json.JsonException) { return Results.BadRequest(new { error = "Event payload must be valid JSON." }); }
            var persisted = new BuilderPlatformEvent { TenantId = r.TenantId, Type = r.Type, PayloadJson = r.PayloadJson };
            db.PlatformEvents.Add(persisted);
            await db.SaveChangesAsync(t);
            await q.Enqueue(new PlatformEvent(persisted.Id, persisted.TenantId, persisted.Type, persisted.PayloadJson, persisted.CreatedAt), t);
            persisted.Status = PlatformEventStatus.Queued;
            await db.SaveChangesAsync(t);
            return Results.Accepted(value: new { persisted.Id, persisted.Status });
        }).RequireAuthorization().WithTags("Platform Events");
        e.MapGet("/platform-events", async (Guid tenantId, PlatformEventStatus? status, ClaimsPrincipal user, BuilderDbContext db, CancellationToken t) =>
        {
            if (!CanOperate(user)) return Results.Forbid();
            var values = await db.PlatformEvents.AsNoTracking()
                .Where(x => x.TenantId == tenantId && (status == null || x.Status == status))
                .OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync(t);
            return Results.Ok(values);
        }).RequireAuthorization().WithTags("Platform Events");
        e.MapPost("/platform-events/{id:guid}/retry", async (Guid id, Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, PlatformEventQueue q, CancellationToken t) =>
        {
            if (!CanOperate(user)) return Results.Forbid();
            var value = await db.PlatformEvents.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, t);
            if (value is null) return Results.NotFound();
            if (value.Status != PlatformEventStatus.Failed) return Results.Conflict(new { error = "Only failed events can be retried." });
            var previousAttempts = value.Attempts;
            value.Status = PlatformEventStatus.Queued;
            // The automatic retry budget is exhausted for Failed events. An
            // explicit operator retry starts a fresh bounded retry cycle.
            value.Attempts = 0;
            value.Error = null;
            value.UpdatedAt = DateTimeOffset.UtcNow;
            db.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = tenantId,
                EventType = "PlatformEventRetried",
                ResourceType = "PlatformEvent",
                ResourceId = value.Id,
                ActorId = ApplicationEditingPolicy.UserId(user),
                DataJson = System.Text.Json.JsonSerializer.Serialize(new { previousAttempts })
            });
            await db.SaveChangesAsync(t);
            await q.Enqueue(new PlatformEvent(value.Id, value.TenantId, value.Type, value.PayloadJson, value.CreatedAt), t);
            return Results.Accepted(value: new { value.Id, value.Status });
        }).RequireAuthorization().WithTags("Platform Events");
        return e;
    }

    private static bool CanOperate(ClaimsPrincipal user) => BuilderRoleNames.IsSystemAdmin(user) ||
        user.IsInRole(BuilderRoleNames.TenantAdmin) || user.IsInRole(BuilderRoleNames.Developer);
}
