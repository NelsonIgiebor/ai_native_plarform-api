 
namespace SorteFederation.Builders.Endpoints;

public sealed record UpdateNotificationPreferencesRequest(Guid TenantId, string? RecipientId,
    bool InAppEnabled, bool WorkflowTaskEnabled, bool WorkflowReminderEnabled,
    bool? WorkflowTaskEmailEnabled = null);

public sealed class NotificationEndpoints : SorteFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapNotificationEndpoints(endpoints);

public static IEndpointRouteBuilder MapNotificationEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/notifications", async (CreateNotificationRequest request, ClaimsPrincipal user, NotificationService service, CancellationToken token) =>
        {
            if (!BuilderApplicationCreationPolicy.CanGenerateForTenant(user, request.TenantId, out var authorizedTenantId)) return Results.Forbid();
            var notification = await service.Create(request with { TenantId = authorizedTenantId }, user, token);
            return notification is null ? Results.NoContent() : Results.Ok(notification);
        }).WithTags("Notifications");

        endpoints.MapGet("/notifications", async (Guid tenantId, string? recipientId, bool unreadOnly, ClaimsPrincipal user, NotificationService service, CancellationToken token) =>
        {
            if (!BuilderApplicationCreationPolicy.CanGenerateForTenant(user, tenantId, out var authorizedTenantId)) return Results.Forbid();
            var ownId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.Identity?.Name ?? throw new UnauthorizedAccessException();
            var effectiveRecipient = BuilderRoleNames.IsSystemAdmin(user) && !string.IsNullOrWhiteSpace(recipientId) ? recipientId.Trim() : ownId;
            return Results.Ok(await service.List(authorizedTenantId, effectiveRecipient, unreadOnly, token));
        }).WithTags("Notifications");

        endpoints.MapPost("/notifications/{id:guid}/read", async (Guid id, Guid tenantId, ClaimsPrincipal user, NotificationService service, CancellationToken token) =>
        {
            if (!BuilderApplicationCreationPolicy.CanGenerateForTenant(user, tenantId, out var authorizedTenantId)) return Results.Forbid();
            var marked = await service.MarkRead(authorizedTenantId, id,
                user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.Identity?.Name ?? throw new UnauthorizedAccessException(), token);
            return marked ? Results.NoContent() : Results.NotFound();
        }).WithTags("Notifications");

        endpoints.MapGet("/notifications/preferences", async (Guid tenantId, string? recipientId, ClaimsPrincipal user,
            BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderApplicationCreationPolicy.CanGenerateForTenant(user, tenantId, out var authorizedTenantId)) return Results.Forbid();
            var ownId = ApplicationEditingPolicy.UserId(user) ?? user.Identity?.Name;
            var targetId = BuilderRoleNames.IsSystemAdmin(user) && !string.IsNullOrWhiteSpace(recipientId)
                ? recipientId.Trim() : ownId;
            if (string.IsNullOrWhiteSpace(targetId) || targetId.Length > 200) return Results.Forbid();
            var stored = await db.NotificationPreferences.AsNoTracking().SingleOrDefaultAsync(
                x => x.TenantId == authorizedTenantId && x.RecipientId == targetId, token);
            return Results.Ok(new
            {
                tenantId = authorizedTenantId,
                recipientId = targetId,
                inAppEnabled = stored?.InAppEnabled ?? true,
                workflowTaskEnabled = stored?.WorkflowTaskEnabled ?? true,
                workflowReminderEnabled = stored?.WorkflowReminderEnabled ?? true,
                workflowTaskEmailEnabled = stored?.WorkflowTaskEmailEnabled ?? true
            });
        }).WithTags("Notifications");

        endpoints.MapPut("/notifications/preferences", async (UpdateNotificationPreferencesRequest request,
            ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderApplicationCreationPolicy.CanGenerateForTenant(user, request.TenantId, out var authorizedTenantId)) return Results.Forbid();
            var ownId = ApplicationEditingPolicy.UserId(user) ?? user.Identity?.Name;
            var targetId = BuilderRoleNames.IsSystemAdmin(user) && !string.IsNullOrWhiteSpace(request.RecipientId)
                ? request.RecipientId.Trim() : ownId;
            if (string.IsNullOrWhiteSpace(targetId) || targetId.Length > 200) return Results.BadRequest(new { error = "A valid notification recipient is required." });
            var preference = await db.NotificationPreferences.SingleOrDefaultAsync(
                x => x.TenantId == authorizedTenantId && x.RecipientId == targetId, token);
            var actorId = ApplicationEditingPolicy.UserId(user);
            if (preference is null)
            {
                preference = new BuilderNotificationPreference
                {
                    TenantId = authorizedTenantId,
                    RecipientId = targetId,
                    CreatedByUserId = actorId
                };
                db.NotificationPreferences.Add(preference);
            }
            else
            {
                preference.Version++;
                preference.UpdatedAt = DateTimeOffset.UtcNow;
                preference.UpdatedByUserId = actorId;
            }
            preference.InAppEnabled = request.InAppEnabled;
            preference.WorkflowTaskEnabled = request.WorkflowTaskEnabled;
            preference.WorkflowReminderEnabled = request.WorkflowReminderEnabled;
            preference.WorkflowTaskEmailEnabled = request.WorkflowTaskEmailEnabled ?? preference.WorkflowTaskEmailEnabled;
            db.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = authorizedTenantId,
                EventType = "NotificationPreferencesUpdated",
                ResourceType = "NotificationPreference",
                ResourceId = preference.Id,
                ActorId = actorId,
                DataJson = System.Text.Json.JsonSerializer.Serialize(new
                {
                    recipientId = targetId,
                    request.InAppEnabled,
                    request.WorkflowTaskEnabled,
                    request.WorkflowReminderEnabled,
                    preference.WorkflowTaskEmailEnabled
                })
            });
            try
            {
                await db.SaveChangesAsync(token);
                return Results.Ok(new
                {
                    tenantId = authorizedTenantId,
                    recipientId = targetId,
                    preference.InAppEnabled,
                    preference.WorkflowTaskEnabled,
                    preference.WorkflowReminderEnabled,
                    preference.WorkflowTaskEmailEnabled
                });
            }
            catch (DbUpdateConcurrencyException)
            { return Results.Conflict(new { error = "Notification preferences were changed by another request. Reload and retry." }); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            { return Results.Conflict(new { error = "Notification preferences were created by another request. Reload and retry." }); }
        }).WithTags("Notifications");

        return endpoints;
    }
}
