
namespace UppaFederation.Builders.Services;

/// <summary>
/// Creates and manages tenant notifications and related delivery preferences.
/// </summary>
/// <param name="db">The database context used to access notification data.</param>
/// <param name="logger">The logger used to record notification service activity.</param>
public sealed class NotificationService(BuilderDbContext db, ILogger<NotificationService> logger)
{
    /// <summary>
    /// Determines whether a recipient is an active user of the specified tenant.
    /// </summary>
    /// <remarks>An invalid recipient identifier returns <see langword="false"/>.</remarks>
    /// <param name="tenantId">The identifier of the tenant.</param>
    /// <param name="recipientId">The string representation of the user's identifier.</param>
    /// <param name="token">A cancellation token that can be used to cancel the operation.</param>
    /// <returns>A task whose result is <see langword="true"/> when the recipient is an active application user belonging to the
    /// specified tenant; otherwise, <see langword="false"/>.</returns>
    public Task<bool> IsActiveTenantUser(Guid tenantId, string recipientId, CancellationToken token) =>
        Guid.TryParse(recipientId, out var userId)
            ? db.ApplicationUsers.IgnoreQueryFilters().AnyAsync(x => x.Id == userId && x.TenantId == tenantId &&
                x.IsActive && x.RecordState == RecordState.Active, token)
            : Task.FromResult(false);

    /// <summary>
    /// Creates a builder notification.
    /// </summary>
    /// <param name="request">The notification creation request.</param>
    /// <param name="user">The principal creating the notification.</param>
    /// <param name="token">A token that can cancel the operation.</param>
    /// <returns>The created notification, or null if it could not be created.</returns>
    public async Task<BuilderNotification?> Create(CreateNotificationRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
        => await CreateCore(request, user, null, token);

    /// <summary>
    /// Creates a builder notification from a platform event.
    /// </summary>
    /// <param name="request">The notification creation request.</param>
    /// <param name="platformEventId">The identifier of the platform event.</param>
    /// <param name="user">The principal creating the notification.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The created notification, or <see langword="null"/> when no notification is created.</returns>
    /// <exception cref="ArgumentException"><paramref name="platformEventId"/> is <see cref="Guid.Empty"/>.</exception>
    public async Task<BuilderNotification?> CreateFromPlatformEvent(CreateNotificationRequest request,
        Guid platformEventId, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        if (platformEventId == Guid.Empty) throw new ArgumentException("Platform event id is required.");
        return await CreateCore(request, user, platformEventId, token);
    }

    /// <summary>
    /// Creates or retrieves a tenant notification and queues its platform event.
    /// </summary>
    /// <param name="request">The notification creation request.</param>
    /// <param name="user">The principal creating the notification.</param>
    /// <param name="notificationId">An existing notification identifier to retrieve, or null to create a new notification.</param>
    /// <param name="token">A token to cancel the asynchronous operation.</param>
    /// <returns>The existing or newly created notification; otherwise null when the recipient is inactive or notification
    /// preferences suppress delivery.</returns>
    /// <exception cref="ArgumentException">Required fields are missing, notification fields exceed length limits, or ActionUrl is invalid.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not authorized to create a notification for another user.</exception>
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

    /// <summary>
    /// Determines whether a notification type represents a workflow task notification.
    /// </summary>
    /// <remarks>The comparison is case-insensitive.</remarks>
    /// <param name="type">The notification type to evaluate.</param>
    /// <returns><see langword="true"/> when the type is workflow-task-assigned or workflow-approval; otherwise, <see
    /// langword="false"/>.</returns>
    private static bool IsWorkflowTaskNotification(string? type) =>
        string.Equals(type, "workflow-task-assigned", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "workflow-approval", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Determines whether a notification type represents a workflow task reminder.
    /// </summary>
    /// <param name="type">The notification type.</param>
    /// <returns><see langword="true"/> when <paramref name="type"/> is "workflow-task-reminder", ignoring case; otherwise, <see
    /// langword="false"/>.</returns>
    private static bool IsWorkflowReminder(string? type) =>
        string.Equals(type, "workflow-task-reminder", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Lists notifications for a tenant recipient, optionally restricted to unread notifications.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant.</param>
    /// <param name="recipientId">The identifier of the notification recipient.</param>
    /// <param name="unreadOnly">Whether to include only unread notifications.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains up to 100 notifications ordered from
    /// newest to oldest.</returns>
    public Task<List<BuilderNotification>> List(Guid tenantId, string recipientId, bool unreadOnly, CancellationToken token) =>
        db.Notifications.AsNoTracking().Where(x => x.TenantId == tenantId && x.RecipientId == recipientId && (!unreadOnly || x.ReadAt == null)).OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(token);

    /// <summary>
    /// Marks a notification as read for the specified recipient.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the notification.</param>
    /// <param name="id">The identifier of the notification.</param>
    /// <param name="recipientId">The identifier of the notification recipient.</param>
    /// <param name="token">A cancellation token that can be used to cancel the operation.</param>
    /// <returns><see langword="true"/> when the notification is found and marked as read; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> MarkRead(Guid tenantId, Guid id, string recipientId, CancellationToken token)
    {
        var notification = await db.Notifications.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id && x.RecipientId == recipientId, token);
        if (notification is null) return false;
        notification.ReadAt ??= DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return true;
    }
}
