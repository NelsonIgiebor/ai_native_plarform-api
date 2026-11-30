
namespace SorteFederation.Builders.Services;

public sealed class NotificationService(BuilderDbContext db, ILogger<NotificationService> logger)
{
    public Task<bool> IsActiveTenantUser(Guid tenantId, string recipientId, CancellationToken token) =>
        Guid.TryParse(recipientId, out var userId)
            ? db.ApplicationUsers.IgnoreQueryFilters().AnyAsync(x => x.Id == userId && x.TenantId == tenantId &&
                x.IsActive && x.RecordState == RecordState.Active, token)
            : Task.FromResult(false);

    public async Task<BuilderNotification?> Create(CreateNotificationRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
        => await CreateCore(request, user, null, token);

    public async Task<BuilderNotification?> CreateFromPlatformEvent(CreateNotificationRequest request,
        Guid platformEventId, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        if (platformEventId == Guid.Empty) throw new ArgumentException("Platform event id is required.");
        return await CreateCore(request, user, platformEventId, token);
    }

    private async Task<BuilderNotification?> CreateCore(CreateNotificationRequest request,
        System.Security.Claims.ClaimsPrincipal user, Guid? notificationId, CancellationToken token)
    {
        if (notificationId is not null)
        {
            var existing = await db.Notifications.SingleOrDefaultAsync(
                x => x.Id == notificationId && x.TenantId == request.TenantId, token);
            if (existing is not null) return existing;
        }
        if (string.IsNullOrWhiteSpace(request.RecipientId) || string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Message))
            throw new ArgumentException("RecipientId, title, and message are required.");
        var recipient = request.RecipientId.Trim();
        if (!await IsActiveTenantUser(request.TenantId, recipient, token))
        {
            logger.LogWarning("Skipping notification for inactive or non-member user {RecipientId} in tenant {TenantId}.",
                recipient, request.TenantId);
            return null;
        }
        var ownId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name;
        var canTargetOthers = BuilderRoleNames.IsSystemAdmin(user) || user.IsInRole(BuilderRoleNames.TenantAdmin);
        if (!canTargetOthers && !string.Equals(recipient, ownId, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Users may only create notifications for themselves.");
        var title = request.Title.Trim();
        var message = request.Message.Trim();
        var type = request.Type?.Trim();
        var actionUrl = request.ActionUrl?.Trim();
        if (recipient.Length > 200 || title.Length > 300 || message.Length > 4000 || type?.Length > 100)
            throw new ArgumentException("Notification fields exceed their maximum length.");
        if (!string.IsNullOrWhiteSpace(actionUrl))
        {
            if (actionUrl.Length > 2048 || !Uri.TryCreate(actionUrl, UriKind.RelativeOrAbsolute, out var parsed) ||
                (parsed.IsAbsoluteUri && (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                                          string.IsNullOrWhiteSpace(parsed.Host))))
                throw new ArgumentException("ActionUrl must be a relative application path or an HTTPS URL.");
        }
        var preference = await db.NotificationPreferences.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == request.TenantId && x.RecipientId == recipient, token);
        if (preference is not null && (!preference.InAppEnabled ||
            IsWorkflowTaskNotification(type) && !preference.WorkflowTaskEnabled ||
            IsWorkflowReminder(type) && !preference.WorkflowReminderEnabled))
            return null;
        var notification = new BuilderNotification { Id = notificationId ?? Guid.CreateVersion7(), TenantId = request.TenantId, RecipientId = recipient, Title = title, Message = message, Type = type, ActionUrl = actionUrl };
        db.Notifications.Add(notification);
        db.PlatformEvents.Add(new BuilderPlatformEvent
        {
            TenantId = request.TenantId,
            Type = "notification.created",
            Status = PlatformEventStatus.Queued,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                notificationId = notification.Id,
                recipientId = recipient,
                title,
                message,
                type,
                actionUrl
            })
        });
        await db.SaveChangesAsync(token);
        return notification;
    }

    private static bool IsWorkflowTaskNotification(string? type) =>
        string.Equals(type, "workflow-task-assigned", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "workflow-approval", StringComparison.OrdinalIgnoreCase);

    private static bool IsWorkflowReminder(string? type) =>
        string.Equals(type, "workflow-task-reminder", StringComparison.OrdinalIgnoreCase);

    public Task<List<BuilderNotification>> List(Guid tenantId, string recipientId, bool unreadOnly, CancellationToken token) =>
        db.Notifications.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecipientId == recipientId && (!unreadOnly || x.ReadAt == null)).OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(token);

    public async Task<bool> MarkRead(Guid tenantId, Guid id, string recipientId, CancellationToken token)
    {
        var notification = await db.Notifications.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id && x.RecipientId == recipientId, token);
        if (notification is null) return false;
        notification.ReadAt ??= DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return true;
    }
}
