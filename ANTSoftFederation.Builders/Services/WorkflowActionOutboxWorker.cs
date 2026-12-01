using System.Security.Cryptography;
using SorteFederation.Shared.Models;

namespace SorteFederation.Builders.Services;

/// <summary>Claims persisted workflow side effects and resumes the graph after successful delivery.</summary>
public sealed class WorkflowActionOutboxWorker(
    IServiceScopeFactory scopes,
    ILogger<WorkflowActionOutboxWorker> logger) : BackgroundService
{
    private static readonly TimeSpan LeaseRenewalInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var metadata = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
                    var tenants = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
                        .Select(workflow => workflow.TenantId).Distinct().ToListAsync(stoppingToken);
                    foreach (var tenantId in tenants)
                    {
                        try
                        {
                            await ClaimAndDispatchAsync(tenantId, stoppingToken);
                        }
                        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            logger.LogError(exception,
                                "Workflow outbox processing failed for tenant {TenantId}; continuing with other tenants.",
                                tenantId);
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception exception) { logger.LogError(exception, "Workflow action outbox cycle failed."); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task ClaimAndDispatchAsync(Guid tenantId, CancellationToken token)
    {
        await using var claimScope = scopes.CreateAsyncScope();
        var factory = claimScope.ServiceProvider.GetRequiredService<TenantRuntimeContextFactory>();
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var now = DateTimeOffset.UtcNow;
        var staleBefore = now.AddMinutes(-5);
        var strategy = db.Database.CreateExecutionStrategy();
        var claimed = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var actions = await db.WorkflowActions.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowActions"
                WHERE "TenantId" = {tenantId} AND (
                    ("Status" = {(int)WorkflowActionStatus.Pending} AND ("RetryAt" IS NULL OR "RetryAt" <= {now})) OR
                    ("Status" = {(int)WorkflowActionStatus.Processing} AND "UpdatedAt" <= {staleBefore}))
                ORDER BY "CreatedAt"
                LIMIT 20 FOR UPDATE SKIP LOCKED
                """)
                .Where(action => action.TenantId == tenantId)
                .ToListAsync(token);
            foreach (var action in actions)
            {
                action.Status = WorkflowActionStatus.Processing;
                action.LeaseId = Guid.CreateVersion7();
                action.Attempts++;
                action.UpdatedAt = now;
            }
            if (actions.Count > 0) await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return actions.Select(action => new ClaimedAction(
                action.Id, action.WorkflowInstanceId, action.NodeId, action.NodeType,
                action.PayloadJson, action.LeaseId!.Value)).ToArray();
        });

        var actionLeases = claimed.Select(action => StartActionLeaseRenewal(factory, tenantId, action, token)).ToArray();
        try
        {
            for (var index = 0; index < claimed.Length; index++)
            {
                try { await DispatchAsync(tenantId, claimed[index], actionLeases[index].Work.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested && actionLeases[index].Work.IsCancellationRequested)
                {
                    logger.LogInformation("Stopped workflow action {ActionId} because its processing lease could not be renewed.", claimed[index].Id);
                }
                finally { await actionLeases[index].StopAsync(); }
            }
        }
        finally { await StopLeaseRenewalsAsync(actionLeases); }

        await ClaimAndDispatchTriggerEventsAsync(tenantId, factory, token);
    }

    private async Task ClaimAndDispatchTriggerEventsAsync(Guid tenantId, TenantRuntimeContextFactory factory,
        CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var now = DateTimeOffset.UtcNow;
        var staleBefore = now.AddMinutes(-5);
        var strategy = db.Database.CreateExecutionStrategy();
        var claimed = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var events = await db.WorkflowTriggerOutbox.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowTriggerOutbox"
                WHERE "TenantId" = {tenantId} AND (
                    ("Status" = {(int)WorkflowActionStatus.Pending} AND ("RetryAt" IS NULL OR "RetryAt" <= {now})) OR
                    ("Status" = {(int)WorkflowActionStatus.Processing} AND "UpdatedAt" <= {staleBefore}))
                ORDER BY "CreatedAt"
                LIMIT 20 FOR UPDATE SKIP LOCKED
                """)
                .Where(item => item.TenantId == tenantId)
                .ToListAsync(token);
            foreach (var item in events)
            {
                item.Status = WorkflowActionStatus.Processing;
                item.LeaseId = Guid.CreateVersion7();
                item.Attempts++;
                item.UpdatedAt = now;
            }
            if (events.Count > 0) await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return events.Select(item => new ClaimedTriggerEvent(item.Id, item.WorkflowId, item.ObjectId,
                item.RecordId, item.EventName, item.DataJson, item.WorkflowDefinitionJson, item.ActorUserId, item.LeaseId!.Value,
                item.Attempts)).ToArray();
        });

        var eventLeases = claimed.Select(item => StartTriggerLeaseRenewal(factory, tenantId, item, token)).ToArray();
        try
        {
            for (var index = 0; index < claimed.Length; index++)
            {
                var item = claimed[index];
                var workToken = eventLeases[index].Work.Token;
                await using var scope = scopes.CreateAsyncScope();
                try
                {
                    await scope.ServiceProvider.GetRequiredService<TenantWorkflowRuntimeService>()
                        .StartTriggeredAsync(tenantId, item.WorkflowId, item.ObjectId, item.RecordId,
                            item.EventName, item.Id, item.DataJson, item.ActorUserId, workToken,
                            item.WorkflowDefinitionJson);
                    await MarkTriggerEventProcessedAsync(factory, tenantId, item, workToken);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (OperationCanceledException) when (eventLeases[index].Work.IsCancellationRequested)
                {
                    logger.LogInformation("Stopped record-trigger event {EventId} because its processing lease could not be renewed.", item.Id);
                }
                catch (Exception exception)
                {
                    try
                    {
                        await RetryTriggerEventAsync(factory, tenantId, item, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception retryException)
                    {
                        logger.LogError(retryException,
                            "Could not persist retry state for record-trigger event {EventId} in tenant {TenantId}; its lease will expire and allow recovery.",
                            item.Id, tenantId);
                    }
                    logger.LogWarning(exception, "Record-triggered workflow event {EventId} failed on attempt {Attempt} for tenant {TenantId}.",
                        item.Id, item.Attempts, tenantId);
                }
                finally { await eventLeases[index].StopAsync(); }
            }
        }
        finally { await StopLeaseRenewalsAsync(eventLeases); }
    }

    private LeaseRenewal StartActionLeaseRenewal(TenantRuntimeContextFactory factory, Guid tenantId,
        ClaimedAction action, CancellationToken stoppingToken)
    {
        var work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeatStop = new CancellationTokenSource();
        return new(work, heartbeatStop,
            MaintainLeaseAsync(factory, tenantId, "workflow action", action.Id, action.LeaseId,
                heartbeatStop.Token, work));
    }

    private LeaseRenewal StartTriggerLeaseRenewal(TenantRuntimeContextFactory factory, Guid tenantId,
        ClaimedTriggerEvent item, CancellationToken stoppingToken)
    {
        var work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeatStop = new CancellationTokenSource();
        return new(work, heartbeatStop,
            MaintainLeaseAsync(factory, tenantId, "workflow trigger event", item.Id, item.LeaseId,
                heartbeatStop.Token, work));
    }

    private async Task MaintainLeaseAsync(TenantRuntimeContextFactory factory, Guid tenantId,
        string resourceType, Guid resourceId, Guid leaseId, CancellationToken heartbeatToken,
        CancellationTokenSource work)
    {
        using var timer = new PeriodicTimer(LeaseRenewalInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(heartbeatToken))
            {
                await using var db = await factory.CreateForWorkerAsync(tenantId, heartbeatToken);
                var now = DateTimeOffset.UtcNow;
                var renewed = resourceType == "workflow action"
                    ? await db.WorkflowActions.Where(x => x.Id == resourceId && x.TenantId == tenantId &&
                            x.Status == WorkflowActionStatus.Processing && x.LeaseId == leaseId)
                        .ExecuteUpdateAsync(update => update.SetProperty(x => x.UpdatedAt, now), heartbeatToken)
                    : await db.WorkflowTriggerOutbox.Where(x => x.Id == resourceId && x.TenantId == tenantId &&
                            x.Status == WorkflowActionStatus.Processing && x.LeaseId == leaseId)
                        .ExecuteUpdateAsync(update => update.SetProperty(x => x.UpdatedAt, now), heartbeatToken);
                if (renewed == 1) continue;

                logger.LogWarning("Lost the lease for {ResourceType} {ResourceId} in tenant {TenantId}.",
                    resourceType, resourceId, tenantId);
                work.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (heartbeatToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not renew the lease for {ResourceType} {ResourceId}; cancelling its work.",
                resourceType, resourceId);
            work.Cancel();
        }
    }

    private static async Task StopLeaseRenewalsAsync(IReadOnlyList<LeaseRenewal> leases)
    {
        await Task.WhenAll(leases.Select(lease => lease.StopAsync()));
    }

    private static async Task MarkTriggerEventProcessedAsync(TenantRuntimeContextFactory factory, Guid tenantId,
        ClaimedTriggerEvent item, CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        await db.WorkflowTriggerOutbox.Where(x => x.Id == item.Id && x.TenantId == tenantId &&
                x.Status == WorkflowActionStatus.Processing && x.LeaseId == item.LeaseId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, WorkflowActionStatus.Completed)
                .SetProperty(x => x.LeaseId, (Guid?)null)
                .SetProperty(x => x.RetryAt, (DateTimeOffset?)null)
                .SetProperty(x => x.ProcessedAt, DateTimeOffset.UtcNow)
                .SetProperty(x => x.LastError, (string?)null)
                .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), token);
    }

    private static async Task RetryTriggerEventAsync(TenantRuntimeContextFactory factory, Guid tenantId,
        ClaimedTriggerEvent item, CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var entity = await db.WorkflowTriggerOutbox.SingleOrDefaultAsync(x => x.Id == item.Id &&
            x.TenantId == tenantId && x.Status == WorkflowActionStatus.Processing && x.LeaseId == item.LeaseId, token);
        if (entity is null) return;
        var now = DateTimeOffset.UtcNow;
        // Persist a stable diagnostic, not provider/connector/SQL exception text. The full
        // exception is logged by the worker with the event ID for operators to correlate.
        entity.LastError = "Workflow trigger processing failed; inspect server logs using the event ID.";
        entity.LeaseId = null;
        entity.Status = item.Attempts >= 8 ? WorkflowActionStatus.Failed : WorkflowActionStatus.Pending;
        entity.RetryAt = entity.Status == WorkflowActionStatus.Failed ? null : now.AddSeconds(Math.Min(900, 15 * (1 << Math.Min(item.Attempts - 1, 6))));
        entity.UpdatedAt = now;
        await db.SaveChangesAsync(token);
    }

    private async Task DispatchAsync(Guid tenantId, ClaimedAction action, CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            var runtimeFactory = scope.ServiceProvider.GetRequiredService<TenantRuntimeContextFactory>();
            await using (var runtime = await runtimeFactory.CreateForWorkerAsync(tenantId, token))
            {
                var instanceStatus = await runtime.WorkflowInstances.AsNoTracking()
                    .Where(instance =>
                    instance.Id == action.WorkflowInstanceId && instance.TenantId == tenantId &&
                    (instance.Status == WorkflowInstanceStatus.Running ||
                     (action.NodeType == "email-outcome" || action.NodeType == "email-notification") &&
                        instance.Status == WorkflowInstanceStatus.Completed))
                    .Select(instance => (WorkflowInstanceStatus?)instance.Status).SingleOrDefaultAsync(token);
                if (instanceStatus is null)
                {
                    // Cancellation or failure may have happened after the worker claimed
                    // the outbox item. Do not start a new external side effect for it.
                    var workflowRuntime = scope.ServiceProvider.GetRequiredService<TenantWorkflowRuntimeService>();
                    if (action.NodeType is "email-outcome" or "email-notification")
                        await workflowRuntime.CompleteOutcomeNotificationAsync(tenantId, action.Id, action.LeaseId, token);
                    else
                        await workflowRuntime.CompleteActionAsync(tenantId, action.Id, action.LeaseId, token);
                    return;
                }
            }

            using var payload = JsonDocument.Parse(action.PayloadJson);
            var root = payload.RootElement;
            string? connectorResponseJson = null;
            switch (action.NodeType)
            {
                case "email":
                    var recipient = Required(root, "recipient");
                    var subject = Required(root, "subject");
                    var body = Required(root, "body");
                    var sent = await scope.ServiceProvider.GetRequiredService<IMailKitService>()
                        .SendAsync(tenantId, new MailData(recipient, subject, body), token);
                    if (!sent) throw new InvalidOperationException("The tenant email configuration did not send the workflow message.");
                    break;
                case "email-outcome":
                case "email-notification":
                    await SendOutcomeNotificationAsync(scope.ServiceProvider, tenantId, action.Id, action.LeaseId, root, token);
                    await scope.ServiceProvider.GetRequiredService<TenantWorkflowRuntimeService>()
                        .CompleteOutcomeNotificationAsync(tenantId, action.Id, action.LeaseId, token);
                    return;
                case "alert":
                    var alertRecipient = Required(root, "recipient");
                    await CreateAlertAsync(scope.ServiceProvider, tenantId, action, alertRecipient,
                        Required(root, "title"), Required(root, "message"), token);
                    break;
                case "connector":
                    if (!root.TryGetProperty("connectorId", out var connectorValue) ||
                        connectorValue.ValueKind != JsonValueKind.String || !Guid.TryParse(connectorValue.GetString(), out var connectorId))
                        throw new InvalidOperationException("Workflow connector action requires a valid connector id.");
                    connectorResponseJson = await ExecuteWorkflowConnectorAsync(scope.ServiceProvider, tenantId, action.WorkflowInstanceId,
                        connectorId, action.Id, Required(root, "payloadJson"), token);
                    break;
                case "data-update":
                    if (!root.TryGetProperty("updates", out var updates))
                        throw new InvalidOperationException("Workflow data update action requires an updates object.");
                    await scope.ServiceProvider.GetRequiredService<WorkflowRecordUpdateService>()
                        .ApplyAsync(tenantId, action.WorkflowInstanceId, updates, token);
                    break;
                case "delay":
                    // The outbox item's RetryAt is set to the scheduled resume time.
                    // Claiming it means the delay elapsed; completing it resumes the graph.
                    break;
                default:
                    throw new InvalidOperationException($"Workflow action type '{action.NodeType}' is unsupported.");
            }

            await scope.ServiceProvider.GetRequiredService<TenantWorkflowRuntimeService>()
                .CompleteActionAsync(tenantId, action.Id, action.LeaseId, token, connectorResponseJson);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            bool updated;
            try
            {
                updated = await scope.ServiceProvider.GetRequiredService<TenantWorkflowRuntimeService>()
                    .RetryActionAsync(tenantId, action.Id, action.LeaseId, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception retryException)
            {
                logger.LogError(retryException,
                    "Could not persist retry state for workflow action {ActionId} in tenant {TenantId}; its lease will expire and allow recovery.",
                    action.Id, tenantId);
                return;
            }
            if (updated) logger.LogWarning(exception, "Workflow action {ActionId} failed on attempt for tenant {TenantId}; it was scheduled for retry or failed permanently.", action.Id, tenantId);
        }
    }

    private static async Task SendOutcomeNotificationAsync(IServiceProvider services, Guid tenantId, Guid actionId,
        Guid leaseId, JsonElement payload, CancellationToken token)
    {
        var taskNotificationKind = payload.TryGetProperty("notificationKind", out var notificationKindValue) &&
            notificationKindValue.ValueKind == JsonValueKind.String ? notificationKindValue.GetString() : null;
        if (string.Equals(taskNotificationKind, "workflow-task-assigned", StringComparison.OrdinalIgnoreCase))
        {
            var resolution = await ResolveCurrentTaskAssignmentEmailAsync(services, tenantId, payload, token);
            if (resolution.Email is null)
            {
                await services.GetRequiredService<TenantWorkflowRuntimeService>()
                    .SuppressOutcomeNotificationAsync(tenantId, actionId, leaseId, resolution.SuppressionReason!, token);
                return;
            }
            var directSubject = Required(payload, "subject");
            var body = Required(payload, "body");
            var assignmentEmailSent = await services.GetRequiredService<IMailKitService>().SendAsync(tenantId,
                new MailData(resolution.Email!, directSubject, body), token);
            if (!assignmentEmailSent) throw new InvalidOperationException("The tenant email configuration did not send the workflow task notification.");
            return;
        }

        if (payload.TryGetProperty("recipientEmail", out var recipientValue) &&
            recipientValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(recipientValue.GetString()))
        {
            var directSubject = Required(payload, "subject");
            var body = Required(payload, "body");
            var sentToRequester = await services.GetRequiredService<IMailKitService>().SendAsync(tenantId,
                new MailData(recipientValue.GetString()!, directSubject, body), token);
            if (!sentToRequester)
                throw new InvalidOperationException("The tenant email configuration did not send the approval outcome message.");
            return;
        }

        if (!Guid.TryParse(Required(payload, "requesterId"), out var requesterId) ||
            !Guid.TryParse(Required(payload, "workflowId"), out var workflowId))
            throw new InvalidOperationException("The approval outcome notification has invalid requester or workflow references.");
        var notificationKind = payload.TryGetProperty("notificationKind", out var kindValue) &&
            kindValue.ValueKind == JsonValueKind.String ? kindValue.GetString() : null;
        var isApprovalDecision = string.Equals(notificationKind, "approval-decision", StringComparison.OrdinalIgnoreCase);
        var isApprovalStatus = string.Equals(notificationKind, "approval-status", StringComparison.OrdinalIgnoreCase);
        var outcome = Required(payload, "outcome");
        if (!outcome.Equals("approved", StringComparison.OrdinalIgnoreCase) &&
            !outcome.Equals("rejected", StringComparison.OrdinalIgnoreCase) &&
            !(isApprovalDecision && outcome.Equals("returned", StringComparison.OrdinalIgnoreCase)) &&
            !(isApprovalStatus && outcome.Equals("waiting", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The approval outcome notification has an unsupported outcome.");

        var metadata = services.GetRequiredService<BuilderDbContext>();
        var workflow = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.Id == workflowId && item.TenantId == tenantId)
            .Select(item => new { item.ApplicationId, item.Name }).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The workflow for the approval outcome notification was not found.");
        var requester = await metadata.ApplicationUsers.IgnoreQueryFilters().AsNoTracking()
            .Where(user => user.Id == requesterId && user.TenantId == tenantId && user.IsActive &&
                user.DisabledAt == null && user.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                metadata.ApplicationMemberships.IgnoreQueryFilters().Any(membership => membership.TenantId == tenantId &&
                    membership.ApplicationId == workflow.ApplicationId && membership.UserId == requesterId &&
                    membership.IsActive && membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active))
            .Select(user => new { user.Email, user.DisplayName }).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The workflow requester is no longer an active application user.");
        var safeName = System.Net.WebUtility.HtmlEncode(workflow.Name);
        var safeOutcome = System.Net.WebUtility.HtmlEncode(outcome);
        var safeRequesterName = System.Net.WebUtility.HtmlEncode(requester.DisplayName);
        var safeStage = payload.TryGetProperty("approvalStage", out var stageValue) &&
            stageValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(stageValue.GetString())
                ? System.Net.WebUtility.HtmlEncode(stageValue.GetString())
                : null;
        var safeComment = payload.TryGetProperty("comment", out var commentValue) &&
            commentValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(commentValue.GetString())
                ? System.Net.WebUtility.HtmlEncode(commentValue.GetString())
                : null;
        var pendingApprovers = payload.TryGetProperty("pendingApprovers", out var pendingValue) &&
            pendingValue.TryGetInt32(out var pending) ? Math.Max(0, pending) : 0;
        var awaitingParallelApprovers = isApprovalDecision && pendingApprovers > 0;
        var subjectName = new string(workflow.Name.Where(character => !char.IsControl(character)).Take(120).ToArray()).Trim();
        var subjectStage = payload.TryGetProperty("approvalStage", out stageValue) &&
            stageValue.ValueKind == JsonValueKind.String
                ? new string((stageValue.GetString() ?? string.Empty).Where(character => !char.IsControl(character)).Take(100).ToArray()).Trim()
                : string.Empty;
        var subject = isApprovalStatus
            ? $"{subjectName}: waiting for approval"
            : awaitingParallelApprovers
                ? string.IsNullOrWhiteSpace(subjectStage)
                    ? $"{subjectName}: approval update"
                    : $"{subjectName}: approval update — {subjectStage}"
                : isApprovalDecision && safeStage is not null
                    ? $"{subjectName}: {outcome} — {subjectStage}"
                : $"{subjectName}: {outcome}";
        var stageText = string.IsNullOrWhiteSpace(subjectStage) ? string.Empty : $" at {subjectStage}";
        var notificationTitle = isApprovalStatus
            ? $"Approval waiting: {subjectName}"
            : awaitingParallelApprovers
                ? $"Approval update: {subjectName}"
                : $"Approval {outcome}: {subjectName}";
        var notificationMessage = isApprovalStatus
            ? $"Your request is waiting for approval{stageText}." +
              (pendingApprovers > 0 ? $" {pendingApprovers} approval task(s) are pending." : string.Empty)
            : awaitingParallelApprovers
                ? $"An approver recorded an {outcome} decision{stageText}. " +
                  $"The stage is still waiting for {pendingApprovers} other approver(s)." +
                  (commentValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(commentValue.GetString())
                      ? $" Comment: {commentValue.GetString()}" : string.Empty)
            : $"Your approval step{stageText} was {outcome}." +
              (commentValue.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(commentValue.GetString())
                  ? $" Comment: {commentValue.GetString()}" : string.Empty);
        if (notificationMessage.Length > 2000) notificationMessage = notificationMessage[..2000];
        await services.GetRequiredService<NotificationService>().CreateFromPlatformEvent(
            new CreateNotificationRequest(tenantId, requesterId.ToString("D"), notificationTitle,
                notificationMessage, "workflow-approval", $"/builder/workflow-inbox?tenantId={tenantId:D}"),
            StableNotificationId(actionId, requesterId), ElevatedWorker(), token);

        string message;
        if (isApprovalStatus)
        {
            message = $"<p>Hello {safeRequesterName},</p><p>Your request in <strong>{safeName}</strong> is waiting for approval.</p>" +
                (safeStage is null ? string.Empty : $"<p>Current stage: <strong>{safeStage}</strong>.</p>") +
                (pendingApprovers > 0 ? $"<p>{pendingApprovers} approval task(s) are pending.</p>" : string.Empty);
        }
        else if (isApprovalDecision)
        {
            message = awaitingParallelApprovers
                ? $"<p>Hello {safeRequesterName},</p><p>An approver recorded an {safeOutcome} decision at{(safeStage is null ? string.Empty : $" <strong>{safeStage}</strong>")} in <strong>{safeName}</strong>.</p>" +
                  $"<p>The approval stage is still waiting for {pendingApprovers} other approver(s); no final stage outcome has been reached.</p>" +
                  (safeComment is null ? string.Empty : $"<p>Comment: {safeComment}</p>")
                : $"<p>Hello {safeRequesterName},</p><p>The approval step{(safeStage is null ? string.Empty : $" <strong>{safeStage}</strong>")} in <strong>{safeName}</strong> was {safeOutcome}.</p>" +
                (safeComment is null ? string.Empty : $"<p>Comment: {safeComment}</p>");
        }
        else
        {
            message = $"<p>Hello {safeRequesterName},</p><p>Your request in <strong>{safeName}</strong> was {safeOutcome}.</p>";
        }
        if (string.IsNullOrWhiteSpace(requester.Email))
            throw new InvalidOperationException("The workflow requester has no email address configured.");
        var sent = await services.GetRequiredService<IMailKitService>().SendAsync(tenantId,
            new MailData(requester.Email, subject, message), token);
        if (!sent) throw new InvalidOperationException("The tenant email configuration did not send the approval outcome message.");
    }

    private static async Task<TaskAssignmentEmailResolution> ResolveCurrentTaskAssignmentEmailAsync(IServiceProvider services,
        Guid tenantId, JsonElement payload, CancellationToken ct)
    {
        if (!Guid.TryParse(Required(payload, "taskId"), out var taskId) ||
            !Guid.TryParse(Required(payload, "recipientUserId"), out var recipientId) ||
            !payload.TryGetProperty("assignmentGeneration", out var generationValue) ||
            !generationValue.TryGetInt32(out var generation))
            throw new InvalidOperationException("The task assignment notification has invalid task, recipient, or generation data.");
        var assignedTo = Required(payload, "assignedTo");

        var runtimeFactory = services.GetRequiredService<TenantRuntimeContextFactory>();
        await using var runtime = await runtimeFactory.CreateForWorkerAsync(tenantId, ct);
        var assignment = await runtime.WorkflowTasks.AsNoTracking()
            .Where(task => task.Id == taskId && task.TenantId == tenantId)
            .Select(task => new
            {
                task.NotificationGeneration,
                task.AssignedTo,
                task.Completed,
                task.Activated,
                InstanceStatus = task.WorkflowInstance.Status,
                WorkflowId = task.WorkflowInstance.WorkflowId
            }).SingleOrDefaultAsync(ct);
        if (assignment is null || assignment.Completed || !assignment.Activated ||
            assignment.InstanceStatus != WorkflowInstanceStatus.Running ||
            assignment.NotificationGeneration != generation ||
            !string.Equals(assignment.AssignedTo, assignedTo, StringComparison.OrdinalIgnoreCase))
            return TaskAssignmentEmailResolution.Suppress("Task assignment changed or ended before the email was delivered.");

        var metadata = services.GetRequiredService<BuilderDbContext>();
        var applicationId = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
            .Where(workflow => workflow.Id == assignment.WorkflowId && workflow.TenantId == tenantId)
            .Select(workflow => (Guid?)workflow.ApplicationId).SingleOrDefaultAsync(ct);
        if (applicationId is null)
            return TaskAssignmentEmailResolution.Suppress("Workflow application no longer exists.");

        var recipient = await metadata.ApplicationUsers.IgnoreQueryFilters().AsNoTracking()
            .Where(user => user.Id == recipientId && user.TenantId == tenantId && user.IsActive &&
                user.DisabledAt == null && user.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
            .Select(user => new { user.Email }).SingleOrDefaultAsync(ct);
        if (recipient is null || string.IsNullOrWhiteSpace(recipient.Email))
            return TaskAssignmentEmailResolution.Suppress("Recipient is no longer active or has no email address.");

        var isAssignedUser = Guid.TryParse(assignedTo, out var assignedUserId);
        var isActiveMember = await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(membership => membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
                membership.UserId == recipientId && membership.IsActive &&
                membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active, ct);
        var roleKey = assignedTo.ToLowerInvariant();
        var hasAssignedRole = !isAssignedUser &&
            (await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(membership => membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
                    membership.UserId == recipientId && membership.IsActive &&
                    membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    membership.Role.ToLower() == roleKey &&
                    metadata.ApplicationRoles.IgnoreQueryFilters().Any(role => role.TenantId == tenantId &&
                        role.Key.ToLower() == roleKey && role.IsActive &&
                        role.RecordState == SorteFederation.GlobalEnums.RecordState.Active), ct) ||
             await metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(assignment => assignment.TenantId == tenantId && assignment.ApplicationId == applicationId &&
                    assignment.IsActive && assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    assignment.Role.TenantId == tenantId && assignment.Role.IsActive &&
                    assignment.Role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    assignment.Role.Key.ToLower() == roleKey && assignment.Group.TenantId == tenantId &&
                    assignment.Group.IsActive && assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    metadata.UserGroupMemberships.IgnoreQueryFilters().Any(member => member.TenantId == tenantId &&
                        member.GroupId == assignment.GroupId && member.UserId == recipientId && member.IsActive &&
                        member.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        member.User.TenantId == tenantId && member.User.IsActive && member.User.DisabledAt == null &&
                        member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active), ct));
        if (!isActiveMember && !hasAssignedRole)
            return TaskAssignmentEmailResolution.Suppress("Recipient is no longer an active member or role assignee in this application.");

        var directlyMatches = isAssignedUser && assignedUserId == recipientId;

        var now = DateTimeOffset.UtcNow;
        var hasActiveDelegation = await metadata.WorkflowDelegations.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(delegation => delegation.TenantId == tenantId && delegation.ApplicationId == applicationId &&
                delegation.DelegateUserId == recipientId && delegation.IsActive &&
                delegation.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                delegation.StartsAt <= now && delegation.EndsAt >= now &&
                (isAssignedUser
                    ? delegation.DelegatorUserId == assignedUserId && delegation.DelegatorRole == null
                    : delegation.DelegatorUserId == null && delegation.DelegatorRole != null &&
                      delegation.DelegatorRole.ToLower() == assignedTo.ToLower()), ct);

        if (hasActiveDelegation)
        {
            var delegatorStillEligible = false;
            if (isAssignedUser)
            {
                delegatorStillEligible = await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
                    .AnyAsync(membership => membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
                        membership.UserId == assignedUserId && membership.IsActive &&
                        membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                        membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active, ct);
            }
            else
            {
                var delegatorRole = await metadata.ApplicationRoles.IgnoreQueryFilters().AsNoTracking()
                    .Where(role => role.TenantId == tenantId && role.Key.ToLower() == roleKey && role.IsActive &&
                        role.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                    .Select(role => new { role.Id, role.Key })
                    .SingleOrDefaultAsync(ct);

                if (delegatorRole is not null)
                {
                    var hasDirectRoleMember = await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
                        .AnyAsync(membership => membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
                            membership.Role.ToLower() == delegatorRole.Key.ToLower() && membership.IsActive &&
                            membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                            membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active, ct);

                    var hasGroupRoleMember = await metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                        .AnyAsync(roleAssignment => roleAssignment.TenantId == tenantId &&
                            roleAssignment.ApplicationId == applicationId && roleAssignment.RoleId == delegatorRole.Id &&
                            roleAssignment.IsActive && roleAssignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            roleAssignment.Group.TenantId == tenantId && roleAssignment.Group.IsActive &&
                            roleAssignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            metadata.UserGroupMemberships.IgnoreQueryFilters().Any(member => member.TenantId == tenantId &&
                                member.GroupId == roleAssignment.GroupId && member.IsActive &&
                                member.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                                member.User.TenantId == tenantId && member.User.IsActive && member.User.DisabledAt == null &&
                                member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active), ct);

                    delegatorStillEligible = hasDirectRoleMember || hasGroupRoleMember;
                }
            }
            hasActiveDelegation = delegatorStillEligible;
        }
        if (!directlyMatches && !hasAssignedRole && !hasActiveDelegation)
            return TaskAssignmentEmailResolution.Suppress("Recipient is no longer eligible for the task assignment.");

        var emailEnabled = await metadata.NotificationPreferences.AsNoTracking()
            .Where(preference => preference.TenantId == tenantId &&
                preference.RecipientId == recipientId.ToString("D"))
            .Select(preference => (bool?)preference.WorkflowTaskEmailEnabled).SingleOrDefaultAsync(ct);
        return emailEnabled == false
            ? TaskAssignmentEmailResolution.Suppress("Recipient disabled workflow task emails before delivery.")
            : new TaskAssignmentEmailResolution(recipient.Email, null);
    }

    private sealed record TaskAssignmentEmailResolution(string? Email, string? SuppressionReason)
    {
        public static TaskAssignmentEmailResolution Suppress(string reason) => new(null, reason);
    }

    private static async Task<string> ExecuteWorkflowConnectorAsync(IServiceProvider services, Guid tenantId,
        Guid workflowInstanceId, Guid connectorId, Guid workflowActionId, string payloadJson, CancellationToken token)
    {
        var factory = services.GetRequiredService<TenantRuntimeContextFactory>();
        await using var runtime = await factory.CreateForWorkerAsync(tenantId, token);
        var workflowId = await runtime.WorkflowInstances.AsNoTracking()
            .Where(instance => instance.Id == workflowInstanceId && instance.TenantId == tenantId)
            .Select(instance => (Guid?)instance.WorkflowId).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("Workflow instance for the integration action no longer exists.");
        var metadata = services.GetRequiredService<BuilderDbContext>();
        var applicationId = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
            .Where(workflow => workflow.Id == workflowId && workflow.TenantId == tenantId)
            .Select(workflow => (Guid?)workflow.ApplicationId).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("Workflow definition for the integration action no longer exists.");
        return await services.GetRequiredService<ConnectorExecutionService>()
            .ExecuteWorkflowAction(tenantId, applicationId, connectorId, workflowActionId, payloadJson, token);
    }

    private static async Task CreateAlertAsync(IServiceProvider services, Guid tenantId, ClaimedAction action,
        string recipient, string title, string message, CancellationToken token)
    {
        var metadata = services.GetRequiredService<BuilderDbContext>();
        var runtimeFactory = services.GetRequiredService<TenantRuntimeContextFactory>();
        await using var runtime = await runtimeFactory.CreateForWorkerAsync(tenantId, token);
        var instance = await runtime.WorkflowInstances.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == action.WorkflowInstanceId && x.TenantId == tenantId, token)
            ?? throw new InvalidOperationException("The workflow instance for this alert no longer exists.");
        var workflow = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == instance.WorkflowId && x.TenantId == tenantId, token)
            ?? throw new InvalidOperationException("The workflow definition for this alert no longer exists.");

        var memberships = metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == workflow.ApplicationId && x.IsActive &&
                x.RecordState == SorteFederation.GlobalEnums.RecordState.Active && x.User.TenantId == tenantId &&
                x.User.IsActive && x.User.DisabledAt == null && x.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active);
        Guid userId;
        List<Guid> recipients;
        if (Guid.TryParse(recipient, out userId))
            recipients = await memberships.Where(x => x.UserId == userId)
                .Select(x => x.UserId).Distinct().ToListAsync(token);
        else
        {
            var roleKey = recipient.Trim();
            var activeRoleId = await metadata.ApplicationRoles.IgnoreQueryFilters().AsNoTracking()
                .Where(role => role.TenantId == tenantId && role.Key.ToLower() == roleKey.ToLower() && role.IsActive &&
                    role.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                .Select(role => (Guid?)role.Id).SingleOrDefaultAsync(token);
            recipients = activeRoleId is null
                ? []
                : await memberships.Where(x => x.Role.ToLower() == roleKey.ToLower())
                    .Select(x => x.UserId)
                    .Concat(metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                        .Where(assignment => assignment.TenantId == tenantId && assignment.ApplicationId == workflow.ApplicationId &&
                            assignment.RoleId == activeRoleId.Value && assignment.IsActive &&
                            assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            assignment.Group.TenantId == tenantId && assignment.Group.IsActive &&
                            assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                        .SelectMany(assignment => metadata.UserGroupMemberships.IgnoreQueryFilters().Where(member =>
                                member.TenantId == tenantId && member.GroupId == assignment.GroupId && member.IsActive &&
                                member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.TenantId == tenantId &&
                                member.User.IsActive && member.User.DisabledAt == null &&
                                member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)
                            .Select(member => member.UserId)))
                    .Distinct().ToListAsync(token);
        }
        if (recipients.Count == 0)
            throw new InvalidOperationException("Alert recipient must be an active application user id or an assigned application role.");

        var notifications = services.GetRequiredService<NotificationService>();
        foreach (var target in recipients)
        {
            var notificationId = StableNotificationId(action.Id, target);
            await notifications.CreateFromPlatformEvent(new CreateNotificationRequest(
                tenantId, target.ToString(), title, message, "workflow"),
                notificationId, ElevatedWorker(), token);
        }
    }

    private static Guid StableNotificationId(Guid actionId, Guid recipientId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{actionId:N}:{recipientId:N}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static string Required(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidOperationException($"Workflow action payload requires '{name}'.");

    private static System.Security.Claims.ClaimsPrincipal ElevatedWorker() => new(new System.Security.Claims.ClaimsIdentity(
        [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)], "workflow-action-worker"));

    private sealed record ClaimedAction(Guid Id, Guid WorkflowInstanceId, string NodeId, string NodeType, string PayloadJson, Guid LeaseId);
    private sealed record ClaimedTriggerEvent(Guid Id, Guid WorkflowId, Guid ObjectId, Guid RecordId,
        string EventName, string DataJson, string? WorkflowDefinitionJson, string? ActorUserId, Guid LeaseId, int Attempts);
    private sealed class LeaseRenewal(CancellationTokenSource work, CancellationTokenSource heartbeatStop, Task heartbeat)
    {
        private int _stopped;
        public CancellationTokenSource Work { get; } = work;

        public async Task StopAsync()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            heartbeatStop.Cancel();
            try { await heartbeat; }
            finally
            {
                heartbeatStop.Dispose();
                Work.Dispose();
            }
        }
    }
}
