using System.Security.Cryptography;
using System.Text;
using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Services;

public sealed class WorkflowExecutionWorker(
    IServiceScopeFactory scopes,
    ILogger<WorkflowExecutionWorker> logger,
    IConfiguration configuration,
    IHostEnvironment environment) : BackgroundService
{
    private const int MaxTaskNotificationAttempts = 8;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Guid[] tenantIds = [];
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var metadata = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
                    // Runtime instances remain live when a workflow is deactivated. Keep
                    // servicing task due dates, escalation and notifications for tenants
                    // with archived as well as published workflow definitions.
                    tenantIds = await metadata.Workflows.IgnoreQueryFilters()
                        .Select(x => x.TenantId).Distinct().ToArrayAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex) { logger.LogError(ex, "Workflow execution cycle failed."); }

                if (stoppingToken.IsCancellationRequested) break;

                foreach (var tenantId in tenantIds)
                {
                    try
                    {
                        // Keep EF state and service lifetimes isolated between tenants. If a
                        // tenant's maintenance work fails, that scope is disposed before the
                        // next tenant is processed.
                        await using var scope = scopes.CreateAsyncScope();
                        await ProcessTenantAsync(tenantId,
                            scope.ServiceProvider.GetRequiredService<TenantRuntimeContextFactory>(),
                            scope.ServiceProvider.GetRequiredService<BuilderDbContext>(),
                            scope.ServiceProvider.GetRequiredService<NotificationService>(), stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                    catch (Exception exception)
                    {
                        logger.LogError(exception,
                            "Workflow execution failed for tenant {TenantId}; continuing with other tenants.", tenantId);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task ProcessTenantAsync(Guid tenantId, TenantRuntimeContextFactory factory,
        BuilderDbContext metadata, NotificationService notifications, CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var now = DateTimeOffset.UtcNow;

            // Completion requests lock the instance before editing sibling task rows.
            // Use the same order here to avoid a task->instance versus instance->task deadlock.
            var candidateInstanceIds = await db.WorkflowTasks.FromSqlInterpolated($"""
                SELECT task.* FROM builders_runtime."WorkflowTasks" AS task
                WHERE task."TenantId" = {tenantId} AND NOT task."Completed" AND task."Activated"
                  AND (task."DueAt" <= {now} OR task."RetryAt" <= {now} OR task."EscalateAt" <= {now})
                  AND EXISTS (
                    SELECT 1 FROM builders_runtime."WorkflowInstances" AS instance
                    WHERE instance."Id" = task."WorkflowInstanceId"
                      AND instance."TenantId" = task."TenantId"
                      AND instance."Status" = {(int)WorkflowInstanceStatus.Running})
                ORDER BY LEAST(
                    COALESCE(task."DueAt", TIMESTAMPTZ 'infinity'),
                    COALESCE(task."RetryAt", TIMESTAMPTZ 'infinity'),
                    COALESCE(task."EscalateAt", TIMESTAMPTZ 'infinity'))
                LIMIT 100
                """)
                .AsNoTracking()
                .Where(x => x.TenantId == tenantId && !x.Completed && x.Activated)
                .Select(x => x.WorkflowInstanceId).Distinct().ToArrayAsync(token);

            var lockedInstances = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "TenantId" = {tenantId} AND "Id" = ANY({candidateInstanceIds})
                ORDER BY "Id" FOR UPDATE SKIP LOCKED
                """).ToListAsync(token);
            var instanceIds = lockedInstances.Select(x => x.Id).ToArray();

            var tasks = await db.WorkflowTasks.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowTasks"
                WHERE "TenantId" = {tenantId} AND "WorkflowInstanceId" = ANY({instanceIds})
                  AND NOT "Completed" AND "Activated"
                  AND ("DueAt" <= {now} OR "RetryAt" <= {now} OR "EscalateAt" <= {now})
                ORDER BY LEAST(
                    COALESCE("DueAt", TIMESTAMPTZ 'infinity'),
                    COALESCE("RetryAt", TIMESTAMPTZ 'infinity'),
                    COALESCE("EscalateAt", TIMESTAMPTZ 'infinity'))
                LIMIT 100 FOR UPDATE SKIP LOCKED
                """)
                .Where(x => x.TenantId == tenantId && !x.Completed && x.Activated && x.WorkflowInstance.Status == WorkflowInstanceStatus.Running)
                .ToListAsync(token);

            var instances = await db.WorkflowInstances.Where(x => instanceIds.Contains(x.Id) && x.Status == WorkflowInstanceStatus.Running)
                .ToDictionaryAsync(x => x.Id, token);
            var activeTasks = await db.WorkflowTasks
                .Where(x => instanceIds.Contains(x.WorkflowInstanceId) && !x.Completed)
                .ToListAsync(token);
            var tasksByInstance = activeTasks.GroupBy(x => x.WorkflowInstanceId)
                .ToDictionary(group => group.Key, group => group.ToArray());

            foreach (var task in tasks)
            {
                if (!instances.TryGetValue(task.WorkflowInstanceId, out var instance)) continue;
                if (instance.Status != WorkflowInstanceStatus.Running) continue;
                var failed = false;
                if (task.EscalateAt <= now)
                {
                    if (!string.IsNullOrWhiteSpace(task.EscalateTo) &&
                        !string.Equals(task.AssignedTo, task.EscalateTo, StringComparison.OrdinalIgnoreCase))
                    {
                        task.AssignedTo = task.EscalateTo;
                        task.NotificationLeaseId = null;
                        task.NotificationLeaseAt = null;
                        task.NotificationRetryAt = null;
                        task.NotificationSentAt = null;
                        task.NotificationGeneration++;
                        task.NotificationAttempts = 0;
                        task.NotificationLastError = null;
                    }
                    task.EscalateAt = null;
                }
                if (task.RetryAt <= now)
                {
                    task.RetryCount++;
                    task.RetryAt = task.RetryCount < task.MaxRetries ? now.AddSeconds(Math.Min(300, 15 * task.RetryCount)) : null;
                    if (task.RetryCount >= task.MaxRetries)
                    {
                        FailInstance(instance, tasksByInstance.GetValueOrDefault(instance.Id) ?? [], task,
                            task.LastError ?? "Workflow task exceeded its retry limit.", now);
                        failed = true;
                    }
                }
                if (!failed && task.DueAt <= now)
                {
                    FailInstance(instance, tasksByInstance.GetValueOrDefault(instance.Id) ?? [], task,
                        "Workflow task exceeded its due time; the workflow was stopped.", now);
                    failed = true;
                }
                if (!failed)
                {
                    task.Version++;
                    task.UpdatedAt = now;
                }
            }
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        });

        await NotifyNewTasksAsync(tenantId, db, metadata, notifications, token);
        await NotifyDueSoonAsync(tenantId, db, metadata, notifications, token);
    }

    private async Task NotifyNewTasksAsync(Guid tenantId, TenantRuntimeDbContext runtime,
        BuilderDbContext metadata, NotificationService notifications, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var staleBefore = now.AddMinutes(-5);
        var strategy = runtime.Database.CreateExecutionStrategy();
        var claimed = await strategy.ExecuteAsync(async () =>
        {
            runtime.ChangeTracker.Clear();
            await using var transaction = await runtime.Database.BeginTransactionAsync(token);
            var tasks = await runtime.WorkflowTasks.FromSqlInterpolated($"""
                SELECT task.* FROM builders_runtime."WorkflowTasks" AS task
                WHERE task."TenantId" = {tenantId} AND NOT task."Completed" AND task."Activated"
                  AND task."AssignedTo" IS NOT NULL AND task."NotificationSentAt" IS NULL
                  AND task."NotificationAttempts" < {MaxTaskNotificationAttempts}
                  AND (task."NotificationRetryAt" IS NULL OR task."NotificationRetryAt" <= {now})
                  AND (task."NotificationLeaseId" IS NULL OR task."NotificationLeaseAt" <= {staleBefore})
                  AND EXISTS (
                    SELECT 1 FROM builders_runtime."WorkflowInstances" AS instance
                    WHERE instance."Id" = task."WorkflowInstanceId"
                      AND instance."TenantId" = task."TenantId"
                      AND instance."Status" = {(int)WorkflowInstanceStatus.Running})
                ORDER BY task."CreatedAt"
                LIMIT 100 FOR UPDATE OF task SKIP LOCKED
                """)
                .Where(task => task.TenantId == tenantId && !task.Completed && task.Activated)
                .ToListAsync(token);

            foreach (var task in tasks)
            {
                task.NotificationLeaseId = Guid.CreateVersion7();
                task.NotificationLeaseAt = now;
                task.NotificationAttempts++;
                task.NotificationLastError = null;
            }
            if (tasks.Count > 0) await runtime.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return tasks.Select(task => new ClaimedTaskNotification(task.Id, task.WorkflowInstanceId,
                task.Name, task.AssignedTo!, task.NotificationLeaseId!.Value, task.NotificationAttempts,
                task.NotificationGeneration)).ToArray();
        });
        if (claimed.Length == 0) return;

        var instanceIds = claimed.Select(task => task.WorkflowInstanceId).Distinct().ToArray();
        var workflowByInstance = await runtime.WorkflowInstances.AsNoTracking()
            .Where(instance => instanceIds.Contains(instance.Id) && instance.TenantId == tenantId)
            .Select(instance => new { instance.Id, instance.WorkflowId })
            .ToDictionaryAsync(instance => instance.Id, instance => instance.WorkflowId, token);
        var workflowIds = workflowByInstance.Values.Distinct().ToArray();
        var applicationByWorkflow = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
            .Where(workflow => workflowIds.Contains(workflow.Id) && workflow.TenantId == tenantId)
            .Select(workflow => new { workflow.Id, workflow.ApplicationId })
            .ToDictionaryAsync(workflow => workflow.Id, workflow => workflow.ApplicationId, token);
        var applicationIds = applicationByWorkflow.Values.Distinct().ToArray();
        var memberships = await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
            .Where(membership => membership.TenantId == tenantId && applicationIds.Contains(membership.ApplicationId) &&
                membership.IsActive && membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
            .Select(membership => new { membership.ApplicationId, membership.UserId, membership.Role, membership.User.Email })
            .ToListAsync(token);
        var groupRoleMembers = await metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(assignment => assignment.TenantId == tenantId && applicationIds.Contains(assignment.ApplicationId) &&
                assignment.IsActive && assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                assignment.Role.TenantId == tenantId && assignment.Role.IsActive &&
                assignment.Role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                assignment.Group.TenantId == tenantId && assignment.Group.IsActive &&
                assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
            .SelectMany(assignment => metadata.UserGroupMemberships.IgnoreQueryFilters().Where(member =>
                    member.TenantId == tenantId && member.GroupId == assignment.GroupId && member.IsActive &&
                    member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.TenantId == tenantId && member.User.IsActive &&
                    member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .Select(member => new { assignment.ApplicationId, Role = assignment.Role.Key, member.UserId, member.User.Email }))
            .ToListAsync(token);
        var activeDelegations = await GetActiveDelegationsAsync(tenantId, applicationIds, metadata, now, token);
        var emailByRecipient = memberships.Select(member => new { member.UserId, member.Email })
            .Concat(groupRoleMembers.Select(member => new { member.UserId, member.Email }))
            .GroupBy(member => member.UserId)
            .ToDictionary(group => group.Key, group => group.Select(member => member.Email)
                .FirstOrDefault(email => !string.IsNullOrWhiteSpace(email)));
        var candidateRecipientIds = emailByRecipient.Keys.Concat(activeDelegations.Select(item => item.DelegateUserId))
            .Distinct().ToArray();
        var candidateRecipientKeys = candidateRecipientIds.Select(id => id.ToString("D")).ToArray();
        var emailPreferences = await metadata.NotificationPreferences.AsNoTracking()
            .Where(preference => preference.TenantId == tenantId && candidateRecipientKeys.Contains(preference.RecipientId))
            .Select(preference => new { preference.RecipientId, preference.WorkflowTaskEmailEnabled })
            .ToListAsync(token);
        var emailPreferenceByRecipient = emailPreferences
            .GroupBy(preference => preference.RecipientId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().WorkflowTaskEmailEnabled,
                StringComparer.OrdinalIgnoreCase);
        var workflowInboxUrl = BuildWorkflowInboxUrl(tenantId);
        var systemUser = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)],
            "workflow-task-notification-worker"));

        foreach (var task in claimed)
        {
            try
            {
                var claimIsCurrent = await runtime.WorkflowTasks.AsNoTracking().AnyAsync(current =>
                    current.Id == task.Id && current.TenantId == tenantId && !current.Completed && current.Activated &&
                    current.NotificationLeaseId == task.LeaseId && current.NotificationGeneration == task.Generation &&
                    current.AssignedTo == task.AssignedTo &&
                    current.WorkflowInstance.Status == WorkflowInstanceStatus.Running, token);
                if (!claimIsCurrent) continue;
                if (!workflowByInstance.TryGetValue(task.WorkflowInstanceId, out var workflowId) ||
                    !applicationByWorkflow.TryGetValue(workflowId, out var applicationId))
                {
                    await FinishTaskNotificationAsync(runtime, tenantId, task, null,
                        "The workflow application or its active members could not be resolved.", token);
                    continue;
                }

                var assignee = task.AssignedTo.Trim();
                var recipients = Guid.TryParse(assignee, out var userId)
                    ? memberships.Where(member => member.ApplicationId == applicationId && member.UserId == userId)
                        .Select(member => member.UserId).Distinct().ToArray()
                    : memberships.Where(member => member.ApplicationId == applicationId &&
                            string.Equals(member.Role, assignee, StringComparison.OrdinalIgnoreCase)).Select(member => member.UserId)
                        .Concat(groupRoleMembers.Where(member => member.ApplicationId == applicationId &&
                            string.Equals(member.Role, assignee, StringComparison.OrdinalIgnoreCase)).Select(member => member.UserId))
                        .Distinct().ToArray();
                recipients = recipients.Concat(GetDelegatedRecipients(activeDelegations, applicationId, assignee))
                    .Distinct().ToArray();

                foreach (var recipientId in recipients)
                {
                    var notificationId = TaskNotificationId(task.Id, recipientId, task.Generation);
                    await notifications.CreateFromPlatformEvent(new CreateNotificationRequest(
                        tenantId, recipientId.ToString("D"), $"Action required to continue workflow: {task.Name}",
                        "This workflow is waiting for this task to be completed before it can continue.", "workflow-task-assigned",
                        $"/builder/workflow-inbox?tenantId={tenantId:D}"),
                        notificationId, systemUser, token);

                    var recipientKey = recipientId.ToString("D");
                    if (emailPreferenceByRecipient.TryGetValue(recipientKey, out var emailEnabled) && !emailEnabled)
                        continue;
                    if (!emailByRecipient.TryGetValue(recipientId, out var emailAddress) ||
                        string.IsNullOrWhiteSpace(emailAddress))
                    {
                        logger.LogWarning("Workflow task {TaskId} was assigned to user {UserId}, but that user has no email address.",
                            task.Id, recipientId);
                        continue;
                    }

                    var emailNodeId = $"__task-assignment-email-{task.Id:N}-{recipientId:N}-{task.Generation}";
                    var emailExists = await runtime.WorkflowActions.AsNoTracking().AnyAsync(action =>
                        action.TenantId == tenantId && action.WorkflowInstanceId == task.WorkflowInstanceId &&
                        action.NodeId == emailNodeId, token);
                    if (emailExists) continue;

                    var taskTitle = new string(task.Name.Where(character => !char.IsControl(character)).Take(160).ToArray());
                    var inboxLink = workflowInboxUrl is null
                        ? "<p>Sign in to Sorte Builder and open your workflow inbox to continue.</p>"
                        : $"<p><a href=\"{System.Net.WebUtility.HtmlEncode(workflowInboxUrl)}\">Open your workflow inbox</a> to continue.</p>";
                    runtime.WorkflowActions.Add(new BuilderWorkflowAction
                    {
                        TenantId = tenantId,
                        WorkflowInstanceId = task.WorkflowInstanceId,
                        NodeId = emailNodeId,
                        NodeType = "email-notification",
                        PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
                        {
                            notificationKind = "workflow-task-assigned",
                            taskId = task.Id,
                            recipientUserId = recipientId,
                            assignedTo = task.AssignedTo,
                            assignmentGeneration = task.Generation,
                            recipientEmail = emailAddress,
                            subject = $"Approval required: {taskTitle}",
                            body = $"<p>An approval or workflow task is waiting for your action.</p><p><strong>{System.Net.WebUtility.HtmlEncode(taskTitle)}</strong></p>{inboxLink}"
                        })
                    });
                    await runtime.SaveChangesAsync(token);
                }

                await FinishTaskNotificationAsync(runtime, tenantId, task,
                    recipients.Length == 0 && task.Attempts < MaxTaskNotificationAttempts ? NotificationRetryAt(task) : null,
                    recipients.Length == 0 ? "The assignee is not an active member of this application." : null, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                await FinishTaskNotificationAsync(runtime, tenantId, task,
                    task.Attempts < MaxTaskNotificationAttempts ? NotificationRetryAt(task) : null,
                    "Assignment notification delivery failed; inspect server logs using the task ID.", token);
                logger.LogWarning(exception, "Could not notify assignees for workflow task {TaskId} in tenant {TenantId}.",
                    task.Id, tenantId);
            }
        }
    }

    private static DateTimeOffset NotificationRetryAt(ClaimedTaskNotification task) =>
        DateTimeOffset.UtcNow.AddSeconds(Math.Min(900,
            15 * Math.Pow(2, Math.Min(task.Attempts - 1, 6))));

    private string? BuildWorkflowInboxUrl(Guid tenantId)
    {
        var configuredUrl = configuration["Gateway:PublicUrl"];
        if (string.IsNullOrWhiteSpace(configuredUrl) && environment.IsDevelopment())
            configuredUrl = "http://localhost:11000";
        if (!Uri.TryCreate(configuredUrl, UriKind.Absolute, out var gatewayUri) ||
            !string.IsNullOrEmpty(gatewayUri.UserInfo) ||
            (gatewayUri.Scheme != Uri.UriSchemeHttps &&
             !(gatewayUri.Scheme == Uri.UriSchemeHttp && gatewayUri.IsLoopback)))
            return null;

        var inboxUri = new UriBuilder(gatewayUri)
        {
            Path = "/builder/workflow-inbox",
            Query = $"tenantId={tenantId:D}",
            Fragment = string.Empty
        };
        return inboxUri.Uri.AbsoluteUri;
    }

    private static async Task FinishTaskNotificationAsync(TenantRuntimeDbContext runtime, Guid tenantId,
        ClaimedTaskNotification task, DateTimeOffset? retryAt, string? error, CancellationToken token)
    {
        await runtime.WorkflowTasks.Where(current => current.Id == task.Id && current.TenantId == tenantId &&
                current.NotificationLeaseId == task.LeaseId && current.NotificationSentAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(current => current.NotificationLeaseId, (Guid?)null)
                .SetProperty(current => current.NotificationLeaseAt, (DateTimeOffset?)null)
                .SetProperty(current => current.NotificationRetryAt, retryAt)
                .SetProperty(current => current.NotificationSentAt, retryAt == null
                    && error is null ? (DateTimeOffset?)DateTimeOffset.UtcNow
                    : null)
                .SetProperty(current => current.NotificationLastError, error), token);
    }

    private static Guid TaskNotificationId(Guid taskId, Guid recipientId, int generation)
    {
        var key = $"workflow-task-assigned:{taskId:N}:{recipientId:N}:{generation}";
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }

    private async Task NotifyDueSoonAsync(Guid tenantId, TenantRuntimeDbContext runtime, BuilderDbContext metadata,
        NotificationService notifications, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var dueBy = now.AddHours(1);
        var memberships = metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
            .Where(membership => membership.TenantId == tenantId && membership.IsActive &&
                membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active);
        var systemUser = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)], "workflow-reminder-worker"));

        DateTimeOffset? cursorDueAt = null;
        Guid? cursorTaskId = null;
        while (true)
        {
            var query = runtime.WorkflowTasks.AsNoTracking()
                .Where(task => task.TenantId == tenantId && !task.Completed && task.Activated &&
                    task.AssignedTo != null && task.DueAt > now && task.DueAt <= dueBy &&
                    task.WorkflowInstance.Status == WorkflowInstanceStatus.Running);
            if (cursorDueAt is { } dueCursor && cursorTaskId is { } idCursor)
                query = query.Where(task => task.DueAt > dueCursor || task.DueAt == dueCursor && task.Id.CompareTo(idCursor) > 0);

            var page = await query.OrderBy(task => task.DueAt).ThenBy(task => task.Id)
                .Select(task => new { task.Id, task.Name, task.AssignedTo, task.DueAt, task.WorkflowInstance.WorkflowId })
                .Take(500).ToListAsync(token);
            if (page.Count == 0) break;

            var workflowIds = page.Select(task => task.WorkflowId).Distinct().ToArray();
            var applications = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
                .Where(workflow => workflowIds.Contains(workflow.Id) && workflow.TenantId == tenantId)
                .Select(workflow => new { workflow.Id, workflow.ApplicationId })
                .ToDictionaryAsync(workflow => workflow.Id, workflow => workflow.ApplicationId, token);
            var pageApplicationIds = applications.Values.Distinct().ToArray();
            var groupRoleMembers = await metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(assignment => assignment.TenantId == tenantId && pageApplicationIds.Contains(assignment.ApplicationId) &&
                    assignment.IsActive && assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    assignment.Role.TenantId == tenantId && assignment.Role.IsActive &&
                    assignment.Role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    assignment.Group.TenantId == tenantId && assignment.Group.IsActive &&
                    assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .SelectMany(assignment => metadata.UserGroupMemberships.IgnoreQueryFilters().Where(member =>
                        member.TenantId == tenantId && member.GroupId == assignment.GroupId && member.IsActive &&
                        member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.TenantId == tenantId && member.User.IsActive &&
                        member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                    .Select(member => new { assignment.ApplicationId, Role = assignment.Role.Key, member.UserId }))
                .ToListAsync(token);
            var activeDelegations = await GetActiveDelegationsAsync(tenantId, pageApplicationIds, metadata, now, token);

            foreach (var task in page)
            {
                if (!applications.TryGetValue(task.WorkflowId, out var applicationId) || task.DueAt is not { } dueAt) continue;
                var assignee = task.AssignedTo!.Trim();
                List<Guid> recipients;
                if (Guid.TryParse(assignee, out var userId))
                    recipients = await memberships.Where(membership => membership.ApplicationId == applicationId && membership.UserId == userId)
                        .Select(membership => membership.UserId).Distinct().ToListAsync(token);
                else
                {
                    var directRoleRecipients = await memberships.Where(membership => membership.ApplicationId == applicationId &&
                            membership.Role.ToLower() == assignee.ToLower())
                        .Select(membership => membership.UserId).Distinct().ToListAsync(token);
                    recipients = directRoleRecipients.Concat(groupRoleMembers.Where(member => member.ApplicationId == applicationId &&
                        string.Equals(member.Role, assignee, StringComparison.OrdinalIgnoreCase)).Select(member => member.UserId))
                        .Distinct().ToList();
                }
                recipients = recipients.Concat(GetDelegatedRecipients(activeDelegations, applicationId, assignee))
                    .Distinct().ToList();

                foreach (var recipientId in recipients)
                {
                    var notificationId = ReminderNotificationId(task.Id, dueAt, recipientId);
                    try
                    {
                        await notifications.CreateFromPlatformEvent(new CreateNotificationRequest(
                            tenantId, recipientId.ToString(), "Workflow task due soon",
                            $"{task.Name} is due at {dueAt:yyyy-MM-dd HH:mm} UTC.", "workflow-task-reminder"),
                            notificationId, systemUser, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        logger.LogWarning(exception, "Could not create a due-soon reminder for workflow task {TaskId} and user {UserId}.", task.Id, recipientId);
                    }
                }
            }

            var last = page[^1];
            cursorDueAt = last.DueAt;
            cursorTaskId = last.Id;
            if (page.Count < 500) break;
        }
    }

    private static Guid ReminderNotificationId(Guid taskId, DateTimeOffset dueAt, Guid recipientId)
    {
        var key = $"workflow-task-reminder:{taskId:N}:{dueAt.UtcDateTime.Ticks}:{recipientId:N}";
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }

    private static async Task<List<ActiveWorkflowDelegation>> GetActiveDelegationsAsync(Guid tenantId,
        Guid[] applicationIds, BuilderDbContext metadata, DateTimeOffset now, CancellationToken token)
    {
        if (applicationIds.Length == 0) return [];
        return await metadata.WorkflowDelegations.IgnoreQueryFilters().AsNoTracking()
            .Where(delegation => delegation.TenantId == tenantId && applicationIds.Contains(delegation.ApplicationId) &&
                delegation.IsActive && delegation.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                delegation.StartsAt <= now && delegation.EndsAt >= now &&
                (delegation.DelegatorUserId != null
                    ? metadata.ApplicationMemberships.IgnoreQueryFilters().Any(membership => membership.TenantId == tenantId &&
                        membership.ApplicationId == delegation.ApplicationId && membership.UserId == delegation.DelegatorUserId.Value &&
                        membership.IsActive && membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                        membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                    : delegation.DelegatorRole != null && metadata.ApplicationRoles.IgnoreQueryFilters().Any(role => role.TenantId == tenantId &&
                        role.Key.ToLower() == delegation.DelegatorRole.ToLower() && role.IsActive &&
                        role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        (metadata.ApplicationMemberships.IgnoreQueryFilters().Any(membership => membership.TenantId == tenantId &&
                            membership.ApplicationId == delegation.ApplicationId && membership.Role.ToLower() == role.Key.ToLower() &&
                            membership.IsActive && membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                            membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active) ||
                         metadata.GroupRoleAssignments.IgnoreQueryFilters().Any(assignment => assignment.TenantId == tenantId &&
                            assignment.ApplicationId == delegation.ApplicationId && assignment.RoleId == role.Id && assignment.IsActive &&
                            assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active && assignment.Group.TenantId == tenantId &&
                            assignment.Group.IsActive && assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            metadata.UserGroupMemberships.IgnoreQueryFilters().Any(member => member.TenantId == tenantId && member.GroupId == assignment.GroupId &&
                                member.IsActive && member.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                                member.User.TenantId == tenantId && member.User.IsActive && member.User.DisabledAt == null &&
                                member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))))) &&
                metadata.ApplicationMemberships.IgnoreQueryFilters().Any(membership => membership.TenantId == tenantId &&
                    membership.ApplicationId == delegation.ApplicationId && membership.UserId == delegation.DelegateUserId &&
                    membership.IsActive && membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                    membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))
            .Select(delegation => new ActiveWorkflowDelegation(delegation.ApplicationId,
                delegation.DelegatorUserId, delegation.DelegatorRole, delegation.DelegateUserId))
            .ToListAsync(token);
    }

    private static IEnumerable<Guid> GetDelegatedRecipients(IReadOnlyCollection<ActiveWorkflowDelegation> delegations,
        Guid applicationId, string assignee)
    {
        var assignedToUser = Guid.TryParse(assignee, out var userId);
        return delegations.Where(delegation => delegation.ApplicationId == applicationId &&
                (assignedToUser
                    ? delegation.DelegatorUserId == userId && delegation.DelegatorRole == null
                    : delegation.DelegatorUserId == null && string.Equals(delegation.DelegatorRole, assignee, StringComparison.OrdinalIgnoreCase)))
            .Select(delegation => delegation.DelegateUserId);
    }

    private sealed record ActiveWorkflowDelegation(Guid ApplicationId, Guid? DelegatorUserId,
        string? DelegatorRole, Guid DelegateUserId);

    private sealed record ClaimedTaskNotification(Guid Id, Guid WorkflowInstanceId, string Name,
        string AssignedTo, Guid LeaseId, int Attempts, int Generation);

    private static void FailInstance(BuilderWorkflowInstance instance, IReadOnlyCollection<BuilderWorkflowTask> activeTasks,
        BuilderWorkflowTask failedTask, string reason, DateTimeOffset now)
    {
        instance.Status = WorkflowInstanceStatus.Failed;
        instance.LastError = reason;
        instance.UpdatedAt = now;
        instance.Version++;
        foreach (var task in activeTasks)
        {
            task.Completed = true;
            task.CompletedAt = now;
            task.DueAt = null;
            task.EscalateAt = null;
            task.RetryAt = null;
            task.LastError = task.Id == failedTask.Id
                ? reason
                : "Workflow task cancelled because another task failed or timed out.";
            task.DecisionOutcome = task.Id == failedTask.Id ? "failed" : "cancelled";
            task.DecisionComment = null;
            task.DecidedByUserId = null;
            task.Version++;
            task.UpdatedAt = now;
        }
    }
}
