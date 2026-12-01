
namespace SorteFederation.Builders.Services;

public sealed record WorkflowHistoryEntry(Guid Id, string EventType, string? ActorId,
    DateTimeOffset CreatedAt, string? DataJson);
public sealed record WorkflowInstanceTaskSummary(Guid Id, string Name, string? AssignedTo,
    bool Activated, DateTimeOffset? DueAt, DateTimeOffset CreatedAt, bool Completed,
    string? DecisionOutcome, string? DecisionComment, string? DecidedByUserId, DateTimeOffset? CompletedAt);
public sealed record WorkflowInstanceSummary(Guid Id, Guid TenantId, Guid WorkflowId, Guid RecordId,
    WorkflowInstanceStatus Status, string CurrentState, DateTimeOffset CreatedAt,
    IReadOnlyList<WorkflowInstanceTaskSummary> Tasks);
public sealed record WorkflowFailedAction(Guid Id, string NodeId, string NodeType, int Attempts, DateTimeOffset FailedAt,
    string FailureCode);
public sealed record WorkflowFailedApplicationAction(Guid Id, Guid InstanceId, Guid WorkflowId,
    string WorkflowName, string NodeId, string NodeType, int Attempts, DateTimeOffset FailedAt, string FailureCode);
public sealed record WorkflowFailedTriggerEvent(Guid Id, Guid WorkflowId, string WorkflowName, Guid RecordId,
    string EventName, int Attempts, DateTimeOffset FailedAt);

internal static class WorkflowActionFailureSummary
{
    public static string For(string nodeType) => nodeType.Trim().ToLowerInvariant() switch
    {
        "email" => "emailDelivery",
        "email-outcome" => "approvalOutcomeEmail",
        "email-notification" => "workflowEmailNotification",
        "alert" => "alertDelivery",
        "connector" => "connectorDelivery",
        "data-update" => "dataUpdate",
        "delay" => "delayResume",
        _ => "generic"
    };
}

public sealed class TenantWorkflowRuntimeService(BuilderDbContext metadata, TenantRuntimeContextFactory factory, BuilderAuthorizationService authorization, IHttpContextAccessor accessor, AuditService audit)
{
    public async Task<BuilderWorkflowInstance> StartScheduled(StartWorkflowRequest r, CancellationToken t,
        Guid? triggerEventId = null, string? triggerDataJson = null, string? triggeredByUserId = null,
        string? triggerSource = null, string? workflowDefinitionJson = null)
    {
        var workflow = await metadata.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.WorkflowId && x.TenantId == r.TenantId && x.Status == DefinitionStatus.Published, t) ?? throw new InvalidOperationException("Only a published workflow can be started.");
        var definitionJson = workflowDefinitionJson ?? workflow.DefinitionJson;

        await using var db = await factory.CreateForWorkerAsync(r.TenantId, t);

        if (triggerEventId is Guid eventId)
        {
            var previouslyStarted = await db.WorkflowInstances.Include(x => x.Tasks)
                .SingleOrDefaultAsync(x => x.TenantId == r.TenantId && x.TriggerEventId == eventId, t);
            if (previouslyStarted is not null)
            {
                await MarkTriggerEventProcessedAsync(db, eventId, t);
                return previouslyStarted;
            }
        }

        var record = await db.Records.SingleOrDefaultAsync(x => x.Id == r.RecordId && x.TenantId == r.TenantId, t) ?? throw new KeyNotFoundException("Record was not found.");

        if (!await metadata.Objects.AnyAsync(x => x.Id == record.ObjectId && x.TenantId == r.TenantId && x.ApplicationId == workflow.ApplicationId, t)) throw new InvalidOperationException("The selected record does not belong to this workflow's application.");

        var systemUser = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)], "scheduled-job"));

        await authorization.EnsureRecordAccess(r.TenantId, record.ObjectId, record.Id, "read", systemUser, t);

        var existing = await db.WorkflowInstances.Include(x => x.Tasks).SingleOrDefaultAsync(x => x.WorkflowId == r.WorkflowId && x.RecordId == r.RecordId && x.TenantId == r.TenantId && x.Status == WorkflowInstanceStatus.Running, t);

        if (existing is not null)
        {
            if (triggerEventId is Guid existingEventId)
                await MarkTriggerEventProcessedAsync(db, existingEventId, t);
            return existing;
        }

        var instance = new BuilderWorkflowInstance
        {
            TenantId = r.TenantId,
            WorkflowId = r.WorkflowId,
            RecordId = r.RecordId,
            WorkflowDefinitionJson = definitionJson,
            TriggerEventId = triggerEventId,
            TriggerDataJson = triggerDataJson,
            CreatedByUserId = triggeredByUserId ??
                systemUser.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? systemUser.Identity?.Name
        };

        if (WorkflowGraphInterpreter.HasGraph(definitionJson))
        {
            var graph = WorkflowGraphInterpreter.Parse(definitionJson);
            var execution = graph.StartExecution(r.TenantId, triggerDataJson ?? record.DataJson);
            await EnsureResolvedAssigneesActiveAsync(r.TenantId, workflow.Id, execution.Tasks, t);
            instance.ExecutionStateJson = execution.ExecutionStateJson;

            if (execution.ReachedEnd && execution.Tasks.Count == 0 && execution.Actions.Count == 0)
            {
                instance.Status = WorkflowInstanceStatus.Completed;
                instance.CurrentState = execution.Outcome ?? "Completed";
            }
            else
            {
                instance.CurrentState = execution.Actions.FirstOrDefault()?.NodeId ?? execution.Tasks.FirstOrDefault()?.BranchKey ?? "Start";
                foreach (var firstTask in execution.Tasks) instance.Tasks.Add(firstTask);
                QueueApprovalWaitingEmails(db, instance, graph, execution.Tasks);
                AddPlannedActions(db, r.TenantId, instance.Id, execution.Actions);
            }
        }
        else AddLegacyTasks(instance, r.TenantId, definitionJson);

        db.WorkflowInstances.Add(instance);
        if (triggerEventId is Guid startedEventId)
            await MarkTriggerEventProcessedAsync(db, startedEventId, t, save: false);
        try { await db.SaveChangesAsync(t); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();

            var concurrent = await db.WorkflowInstances.Include(x => x.Tasks)
                                     .SingleOrDefaultAsync(x => x.TenantId == r.TenantId &&
                                         (triggerEventId != null && x.TriggerEventId == triggerEventId ||
                                          x.WorkflowId == r.WorkflowId && x.RecordId == r.RecordId &&
                                          x.Status == WorkflowInstanceStatus.Running), t);
            if (concurrent is not null)
            {
                if (triggerEventId is Guid concurrentEventId)
                    await MarkTriggerEventProcessedAsync(db, concurrentEventId, t);
                return concurrent;
            }
            throw;
        }
        var auditUser = triggeredByUserId is null ? systemUser : new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity([
                new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin),
                new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, triggeredByUserId)
            ], "record-trigger"));
        await WriteAudit(r.TenantId, "workflow.started", instance.Id, new
        {
            r.WorkflowId, r.RecordId,
            source = triggerEventId is null ? "scheduled-job" : triggerSource ?? "record-trigger",
            triggerEventId,
            triggeredByUserId
        }, auditUser, t);

        return instance;
    }

    private static async Task MarkTriggerEventProcessedAsync(TenantRuntimeDbContext db, Guid eventId,
        CancellationToken token, bool save = true)
    {
        var triggerEvent = await db.WorkflowTriggerOutbox.SingleOrDefaultAsync(x => x.Id == eventId, token);
        if (triggerEvent is null || triggerEvent.Status == WorkflowActionStatus.Completed) return;
        triggerEvent.Status = WorkflowActionStatus.Completed;
        triggerEvent.ProcessedAt = DateTimeOffset.UtcNow;
        triggerEvent.LeaseId = null;
        triggerEvent.RetryAt = null;
        triggerEvent.LastError = null;
        triggerEvent.UpdatedAt = DateTimeOffset.UtcNow;
        if (save) await db.SaveChangesAsync(token);
    }

    public async Task StartTriggeredAsync(Guid tenantId, Guid workflowId, Guid objectId, Guid recordId,
        string eventName, Guid eventId, string? dataJson, string? triggeredByUserId, CancellationToken token,
        string? workflowDefinitionJson = null)
    {
        var workflow = await metadata.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == workflowId &&
            x.TenantId == tenantId && x.Status == DefinitionStatus.Published, token);
        if (workflow is null) return;
        var definitionJson = workflowDefinitionJson ?? workflow.DefinitionJson;
        if (!WorkflowGraphInterpreter.MatchesRecordEvent(definitionJson, eventName, objectId)) return;
        if (!await metadata.Objects.AnyAsync(x => x.Id == objectId && x.TenantId == tenantId &&
            x.ApplicationId == workflow.ApplicationId, token)) return;
        if (dataJson is not null)
        {
            using var triggerData = System.Text.Json.JsonDocument.Parse(dataJson);
            if (triggerData.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                throw new ArgumentException("Workflow trigger data must be a JSON object.");
        }
        await StartScheduled(new StartWorkflowRequest(tenantId, workflowId, recordId), token,
            eventId, dataJson, triggeredByUserId, workflowDefinitionJson: definitionJson);
    }
    public async Task<BuilderWorkflowInstance> Start(StartWorkflowRequest r, CancellationToken t)
    {
        var workflow = await metadata.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.WorkflowId && x.TenantId == r.TenantId && x.Status == DefinitionStatus.Published, t) ?? throw new InvalidOperationException("Only a published workflow can be started.");

        var graph = WorkflowGraphInterpreter.HasGraph(workflow.DefinitionJson)
            ? WorkflowGraphInterpreter.Parse(workflow.DefinitionJson)
            : null;
        if (graph is not null && !graph.IsManualStart)
            throw new InvalidOperationException("This workflow is configured to start from record events. Use its configured trigger instead of manual start.");

        await using var db = await factory.CreateAsync(r.TenantId, t);

        var record = await db.Records.SingleOrDefaultAsync(x => x.Id == r.RecordId && x.TenantId == r.TenantId, t) ?? throw new KeyNotFoundException("Record was not found.");

        if (!await metadata.Objects.AnyAsync(x => x.Id == record.ObjectId && x.TenantId == r.TenantId && x.ApplicationId == workflow.ApplicationId, t)) throw new InvalidOperationException("The selected record does not belong to this workflow's application.");
        if (graph?.TriggerObjectId is Guid triggerObjectId && triggerObjectId != record.ObjectId)
            throw new InvalidOperationException("The selected record does not match the data object configured on this workflow trigger.");

        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();

        await authorization.EnsureRecordAccess(r.TenantId, record.ObjectId, record.Id, "read", user, t);

        var existing = await db.WorkflowInstances.Include(x => x.Tasks)
                               .SingleOrDefaultAsync(x => x.WorkflowId == r.WorkflowId &&
                                                          x.RecordId == r.RecordId &&
                                                          x.TenantId == r.TenantId && x.Status == WorkflowInstanceStatus.Running, t);

        if (existing is not null) return existing;

        var instance = new BuilderWorkflowInstance
        {
            TenantId = r.TenantId,
            WorkflowId = r.WorkflowId,
            RecordId = r.RecordId,
            WorkflowDefinitionJson = workflow.DefinitionJson,
            CreatedByUserId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name
        };

        if (graph is not null)
        {
            var execution = graph.StartExecution(r.TenantId, record.DataJson);
            await EnsureResolvedAssigneesActiveAsync(r.TenantId, workflow.Id, execution.Tasks, t);
            instance.ExecutionStateJson = execution.ExecutionStateJson;
            if (execution.ReachedEnd && execution.Tasks.Count == 0 && execution.Actions.Count == 0)
            {
                instance.Status = WorkflowInstanceStatus.Completed;
                instance.CurrentState = execution.Outcome ?? "Completed";
            }
            else
            {
                instance.CurrentState = execution.Actions.FirstOrDefault()?.NodeId ?? execution.Tasks.FirstOrDefault()?.BranchKey ?? "Start";
                foreach (var firstTask in execution.Tasks) instance.Tasks.Add(firstTask);
                QueueApprovalWaitingEmails(db, instance, graph, execution.Tasks);
                AddPlannedActions(db, r.TenantId, instance.Id, execution.Actions);
            }
        }
        else AddLegacyTasks(instance, r.TenantId, workflow.DefinitionJson);

        db.WorkflowInstances.Add(instance);

        try
        {
            await db.SaveChangesAsync(t);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            var concurrent = await db.WorkflowInstances.Include(x => x.Tasks)
                                     .SingleOrDefaultAsync(x => x.WorkflowId == r.WorkflowId &&
                                                                x.RecordId == r.RecordId &&
                                                                x.TenantId == r.TenantId &&
                                                                x.Status == WorkflowInstanceStatus.Running, t);
            if (concurrent is not null) return concurrent;
            throw;
        }
        await WriteAudit(r.TenantId, "workflow.started", instance.Id, new { r.WorkflowId, r.RecordId }, user, t);
        return instance;
    }
    public async Task<bool> Complete(CompleteWorkflowTaskRequest r, CancellationToken t)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        await using var db = await factory.CreateAsync(r.TenantId, t);
        var instanceId = await db.WorkflowTasks.AsNoTracking()
            .Where(x => x.Id == r.TaskId && x.TenantId == r.TenantId)
            .Select(x => (Guid?)x.WorkflowInstanceId).SingleOrDefaultAsync(t);
        if (instanceId is null) return false;

        var strategy = db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(t);
            var lockedInstance = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "Id" = {instanceId.Value} AND "TenantId" = {r.TenantId}
                FOR UPDATE
                """).SingleOrDefaultAsync(t);
            if (lockedInstance is null)
            {
                await transaction.RollbackAsync(t);
                return new TaskCompletionResult(false, instanceId.Value, null);
            }

            var completion = await CompleteLockedAsync(db, r, user, t);
            await transaction.CommitAsync(t);
            return completion;
        });

        if (result.AuditData is not null)
            await WriteAudit(r.TenantId, "workflow.task.completed", result.InstanceId, result.AuditData, user, t);
        return result.Success;
    }

    private async Task<TaskCompletionResult> CompleteLockedAsync(TenantRuntimeDbContext db,
        CompleteWorkflowTaskRequest r, System.Security.Claims.ClaimsPrincipal user, CancellationToken t)
    {
        var task = await db.WorkflowTasks.Include(x => x.WorkflowInstance)
            .SingleOrDefaultAsync(x => x.Id == r.TaskId && x.TenantId == r.TenantId, t);
        if (task is null) return new(false, Guid.Empty, null);
        if (task.Completed) return new(true, task.WorkflowInstanceId, null);

        var decisionComment = string.IsNullOrWhiteSpace(r.Comment) ? null : r.Comment.Trim();
        if (decisionComment?.Length > 2000)
            throw new ArgumentException("Workflow task comments cannot exceed 2,000 characters.");

        if (task.WorkflowInstance.Status != WorkflowInstanceStatus.Running) throw new InvalidOperationException("Tasks can only be completed while the workflow is running."); if (!task.Activated) throw new InvalidOperationException("This workflow task is waiting for its branch dependencies.");

        var record = await db.Records.AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.WorkflowInstance.RecordId && x.TenantId == r.TenantId, t) ?? throw new KeyNotFoundException("Workflow record was not found.");

        await authorization.EnsureObjectAccess(r.TenantId, record.ObjectId, "read", user, t);
        var actedAsDelegate = false;
        if (!string.IsNullOrWhiteSpace(task.AssignedTo) && !BuilderRoleNames.IsSystemAdmin(user) && !user.IsInRole(BuilderRoleNames.TenantAdmin))
        {
            var actor = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ??
                user.FindFirstValue("sub") ?? user.Identity?.Name;
            var isDirectAssignee = string.Equals(task.AssignedTo, actor, StringComparison.OrdinalIgnoreCase);
            if (Guid.TryParse(actor, out var actorUserId))
            {
                isDirectAssignee = false;
                var applicationId = await metadata.Workflows.AsNoTracking()
                    .Where(workflow => workflow.Id == task.WorkflowInstance.WorkflowId && workflow.TenantId == r.TenantId)
                    .Select(workflow => (Guid?)workflow.ApplicationId).SingleOrDefaultAsync(t);
                if (applicationId is Guid workflowApplicationId)
                {
                    if (Guid.TryParse(task.AssignedTo, out var assignedUserId))
                        isDirectAssignee = assignedUserId == actorUserId &&
                            await IsActiveApplicationMember(r.TenantId, workflowApplicationId, actorUserId, t);
                    else
                        isDirectAssignee = await IsActiveRoleMember(r.TenantId, workflowApplicationId,
                            actorUserId, task.AssignedTo, t);
                }
            }
            if (!isDirectAssignee)
            {
                actedAsDelegate = await IsActiveDelegate(r.TenantId, task.WorkflowInstance.WorkflowId, task.AssignedTo, user, t);
                if (!actedAsDelegate) throw new UnauthorizedAccessException("The task is assigned to another user or role.");
            }
        }

        var graphWorkflow = await metadata.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == task.WorkflowInstance.WorkflowId && x.TenantId == r.TenantId, t);

        var pinnedDefinition = task.WorkflowInstance.WorkflowDefinitionJson ?? graphWorkflow?.DefinitionJson;
        if (pinnedDefinition is not null && WorkflowGraphInterpreter.HasGraph(pinnedDefinition))
        {
            var outcome = string.IsNullOrWhiteSpace(r.Outcome) ? "approved" : r.Outcome.Trim().ToLowerInvariant();
            if (outcome is not ("approved" or "rejected" or "returned")) throw new ArgumentException("Workflow task outcome must be approved, rejected, or returned.");
            task.DecisionOutcome = outcome;
            task.DecisionComment = decisionComment;
            task.DecidedByUserId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name;
            var graph = WorkflowGraphInterpreter.Parse(pinnedDefinition);
            var taskContext = graph.ApprovalTaskContext(task.JoinKey);
            var level = taskContext.Level;
            if (outcome == "returned" && !graph.HasApprovalOutcome(task.BranchKey ?? string.Empty, outcome))
                throw new ArgumentException("This approval step has no return-for-correction connection.");

            var actorId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name;

            if (outcome == "approved" && !string.IsNullOrWhiteSpace(actorId) &&
                string.Equals(actorId, task.WorkflowInstance.CreatedByUserId, StringComparison.OrdinalIgnoreCase) &&
                graph.RequiresRequesterSeparation(task.BranchKey ?? string.Empty, level) &&
                !BuilderRoleNames.IsSystemAdmin(user) && !user.IsInRole(BuilderRoleNames.TenantAdmin))
                throw new UnauthorizedAccessException("The workflow requester cannot approve their own request at this approval level.");

            var now = DateTimeOffset.UtcNow;

            var approvalGroup = await db.WorkflowTasks.Where(x => x.WorkflowInstanceId == task.WorkflowInstanceId && x.BranchKey == task.BranchKey && x.JoinKey == task.JoinKey).ToListAsync(t);

            task.Completed = true;
            task.CompletedAt = now;
            var unresolved = approvalGroup.Where(x => x.Id != task.Id && !x.Completed && x.Activated).ToArray();
            var parallelAction = WorkflowGraphInterpreter.ResolveParallelApproval(taskContext.Mode, outcome, unresolved.Length);
            if (parallelAction == WorkflowGraphInterpreter.ParallelApprovalAction.AwaitingOthers)
            {
                QueueApprovalDecisionEmail(db, task, outcome, unresolved.Length);
                task.WorkflowInstance.Version++;
                task.Version++;
                task.WorkflowInstance.UpdatedAt = now;
                task.UpdatedAt = now;
                await db.SaveChangesAsync(t);
                return new(true, task.WorkflowInstanceId,
                    new { r.TaskId, task.Name, outcome, comment = decisionComment, actedAsDelegate, originalAssignee = task.AssignedTo, pendingParallelApprovers = unresolved.Length });
            }
            foreach (var pending in unresolved)
            {
                pending.Completed = true;
                pending.CompletedAt = now;
                pending.LastError = outcome switch
                {
                    "rejected" => "Cancelled because a parallel approver rejected this approval.",
                    "returned" => "Cancelled because a parallel approver returned this item for correction.",
                    _ => "Cancelled because another parallel approver completed the approval."
                };
                pending.DecisionOutcome = "cancelled";
                pending.DecisionComment = null;
                pending.DecidedByUserId = null;
                pending.Version++;
                pending.UpdatedAt = now;
            }
            var continuationData = graph.HasDataUpdateNodes
                ? record.DataJson
                : task.WorkflowInstance.TriggerDataJson ?? record.DataJson;
            var execution = graph.ContinueApprovalLevelExecution(r.TenantId, task.BranchKey ?? string.Empty, level, outcome,
                continuationData, task.ExecutionContextJson,
                task.WorkflowInstance.ExecutionStateJson);
            await EnsureResolvedAssigneesActiveAsync(r.TenantId, task.WorkflowInstance.WorkflowId, execution.Tasks, t);
            task.WorkflowInstance.ExecutionStateJson = execution.ExecutionStateJson;

            foreach (var next in execution.Tasks) db.WorkflowTasks.Add(
                new BuilderWorkflowTask
                {
                    WorkflowInstanceId = task.WorkflowInstanceId,
                    TenantId = r.TenantId,
                    Name = next.Name,
                    AssignedTo = next.AssignedTo,
                    DueAt = next.DueAt,
                    EscalateAt = next.EscalateAt,
                    EscalateTo = next.EscalateTo,
                    BranchKey = next.BranchKey,
                    JoinKey = next.JoinKey,
                    ExecutionContextJson = next.ExecutionContextJson,
                    Activated = true
                });

            QueueApprovalWaitingEmails(db, task.WorkflowInstance, graph, execution.Tasks);
            AddPlannedActions(db, r.TenantId, task.WorkflowInstanceId, execution.Actions);
            QueueApprovalDecisionEmail(db, task, outcome, 0);
            task.WorkflowInstance.Status = WorkflowInstanceStatus.Running;
            task.WorkflowInstance.CurrentState = execution.Actions.FirstOrDefault()?.NodeId
                ?? execution.Tasks.FirstOrDefault()?.BranchKey
                ?? (execution.WaitingAtJoin ? "Waiting at parallel join" : outcome);
            task.WorkflowInstance.Version++;
            task.Version++;
            task.WorkflowInstance.UpdatedAt = DateTimeOffset.UtcNow;
            task.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(t);
            await FinalizeResumedGraphExecutionAsync(db, task.WorkflowInstance, execution, t);
            return new(true, task.WorkflowInstanceId,
                new { r.TaskId, task.Name, outcome, comment = decisionComment, actedAsDelegate, originalAssignee = task.AssignedTo, nextTasks = execution.Tasks.Select(x => x.Name), queuedActions = execution.Actions.Select(x => x.NodeId), workflowStatus = task.WorkflowInstance.Status.ToString() });
        }
        task.Completed = true; task.CompletedAt = DateTimeOffset.UtcNow;
        task.DecisionOutcome = "completed";
        task.DecisionComment = decisionComment;
        task.DecidedByUserId = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name;
        var all = await db.WorkflowTasks.Where(x => x.WorkflowInstanceId == task.WorkflowInstanceId).ToListAsync(t);
        foreach (var dependent in all.Where(x => !x.Activated && !x.Completed && !string.IsNullOrWhiteSpace(x.DependsOn)))
        {
            var dependencies = dependent.DependsOn!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            if (dependencies.Length > 0 && dependencies.All(name => all.Any(x => x.Completed && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))) dependent.Activated = true;
        }

        var remaining = all.Any(x => !x.Completed && x.Activated);

        if (!remaining && all.All(x => x.Completed)) task.WorkflowInstance.Status = WorkflowInstanceStatus.Completed; task.Version++; task.WorkflowInstance.Version++; task.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(t);

        return new(true, task.WorkflowInstanceId, new
        {
            r.TaskId,
            task.Name,
            comment = decisionComment,
            activatedBranches = all.Where(x => x.Activated && !x.Completed).Select(x => x.Name),
            workflowStatus = task.WorkflowInstance.Status.ToString()
        });
    }

    public async Task<bool> Assign(Guid tenantId, Guid taskId, string assignedTo, CancellationToken t)
    {
        if (string.IsNullOrWhiteSpace(assignedTo) || assignedTo.Trim().Length > 200) throw new ArgumentException("AssignedTo is required and must not exceed 200 characters.");

        await using var db = await factory.CreateAsync(tenantId, t);
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var strategy = db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(t);
            var instance = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "TenantId" = {tenantId} AND "Id" = (
                    SELECT "WorkflowInstanceId" FROM builders_runtime."WorkflowTasks"
                    WHERE "TenantId" = {tenantId} AND "Id" = {taskId})
                FOR UPDATE
                """).SingleOrDefaultAsync(t);
            if (instance is null)
            {
                await transaction.RollbackAsync(t);
                return (Found: false, InstanceId: Guid.Empty, PreviousAssignee: (string?)null, AssignedTo: string.Empty);
            }

            var task = await db.WorkflowTasks.SingleOrDefaultAsync(x => x.Id == taskId && x.TenantId == tenantId, t);
            if (task is null)
            {
                await transaction.RollbackAsync(t);
                return (Found: false, InstanceId: Guid.Empty, PreviousAssignee: (string?)null, AssignedTo: string.Empty);
            }

            await EnsureWorkflowManager(tenantId, instance.WorkflowId, user, t);
            var applicationId = await metadata.Workflows.AsNoTracking()
                .Where(x => x.Id == instance.WorkflowId && x.TenantId == tenantId)
                .Select(x => (Guid?)x.ApplicationId).SingleOrDefaultAsync(t)
                ?? throw new KeyNotFoundException("Workflow was not found for this tenant.");
            var nextAssignee = assignedTo.Trim();
            if (!await IsActiveWorkflowAssignee(tenantId, applicationId, nextAssignee, t))
                throw new ArgumentException("Assign the task to an active user in this application or an active application role.");

            if (task.Completed || !task.Activated || instance.Status != WorkflowInstanceStatus.Running)
                throw new InvalidOperationException("Only active tasks in a running workflow can be reassigned.");

            var previousAssignee = task.AssignedTo;
            task.AssignedTo = nextAssignee;
            if (!string.Equals(previousAssignee, task.AssignedTo, StringComparison.OrdinalIgnoreCase))
            {
                task.NotificationLeaseId = null;
                task.NotificationLeaseAt = null;
                task.NotificationRetryAt = null;
                task.NotificationSentAt = null;
                task.NotificationGeneration++;
                task.NotificationAttempts = 0;
                task.NotificationLastError = null;
            }
            task.Version++;
            task.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(t);
            await transaction.CommitAsync(t);
            return (Found: true, InstanceId: instance.Id, PreviousAssignee: previousAssignee, AssignedTo: task.AssignedTo);
        });

        if (!result.Found) return false;
        await WriteAudit(tenantId, "workflow.task.assigned", result.InstanceId,
            new { taskId, previousAssignee = result.PreviousAssignee, assignedTo = result.AssignedTo }, user, t);
        return true;
    }

    private Task<bool> IsActiveWorkflowAssignee(Guid tenantId, Guid applicationId, string assignee,
        CancellationToken token)
    {
        if (Guid.TryParse(assignee, out var userId))
            return metadata.ApplicationMemberships.AsNoTracking().AnyAsync(m => m.TenantId == tenantId &&
                m.ApplicationId == applicationId && m.UserId == userId && m.IsActive &&
                m.RecordState == SorteFederation.GlobalEnums.RecordState.Active && m.User.IsActive &&
                m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active,
                token);

        return metadata.ApplicationRoles.AsNoTracking().AnyAsync(role => role.TenantId == tenantId &&
            role.Key.ToLower() == assignee.ToLower() && role.IsActive &&
            role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
            (metadata.ApplicationMemberships.Any(m => m.TenantId == tenantId && m.ApplicationId == applicationId &&
                 m.IsActive && m.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                 m.Role.ToLower() == role.Key.ToLower() && m.User.IsActive && m.User.DisabledAt == null &&
                 m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active) ||
             metadata.GroupRoleAssignments.Any(assignment => assignment.TenantId == tenantId &&
                 assignment.ApplicationId == applicationId && assignment.RoleId == role.Id &&
                 assignment.IsActive && assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                 assignment.Group.IsActive && assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                 metadata.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                     member.GroupId == assignment.GroupId && member.IsActive &&
                     member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.IsActive &&
                     member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))), token);
    }

    private async Task EnsureResolvedAssigneesActiveAsync(Guid tenantId, Guid workflowId,
        IEnumerable<BuilderWorkflowTask> tasks, CancellationToken token)
    {
        var assignees = tasks.SelectMany(task => new[] { task.AssignedTo, task.EscalateTo })
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (assignees.Length == 0) return;

        var applicationId = await metadata.Workflows.AsNoTracking()
            .Where(workflow => workflow.Id == workflowId && workflow.TenantId == tenantId)
            .Select(workflow => (Guid?)workflow.ApplicationId).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The workflow application for the approval task was not found.");
        foreach (var assignee in assignees)
            if (!await IsActiveWorkflowAssignee(tenantId, applicationId, assignee!, token))
                throw new InvalidOperationException("A resolved approval assignee is not an active user or role in this workflow's application.");
    }

    private async Task<bool> IsActiveRoleMember(Guid tenantId, Guid applicationId, Guid userId,
        string assignedRole, CancellationToken token)
    {
        var normalizedRole = assignedRole.ToLowerInvariant();
        if (await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking().AnyAsync(membership =>
                membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
                membership.UserId == userId && membership.IsActive &&
                membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
                membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                membership.Role.ToLower() == normalizedRole &&
                metadata.ApplicationRoles.Any(role => role.TenantId == tenantId &&
                    role.Key.ToLower() == normalizedRole && role.IsActive &&
                    role.RecordState == SorteFederation.GlobalEnums.RecordState.Active), token)) return true;

        return await metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking().AnyAsync(assignment =>
            assignment.TenantId == tenantId && assignment.ApplicationId == applicationId && assignment.IsActive &&
            assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
            assignment.Role.TenantId == tenantId && assignment.Role.Key.ToLower() == normalizedRole &&
            assignment.Role.IsActive && assignment.Role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
            assignment.Group.TenantId == tenantId && assignment.Group.IsActive &&
            assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
            metadata.UserGroupMemberships.IgnoreQueryFilters().Any(member => member.TenantId == tenantId &&
                member.GroupId == assignment.GroupId && member.UserId == userId && member.IsActive &&
                member.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                member.User.TenantId == tenantId && member.User.IsActive && member.User.DisabledAt == null &&
                member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active), token);
    }

    private Task<bool> IsActiveApplicationMember(Guid tenantId, Guid applicationId, Guid userId,
        CancellationToken token) => metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
        .AnyAsync(membership => membership.TenantId == tenantId && membership.ApplicationId == applicationId &&
            membership.UserId == userId && membership.IsActive &&
            membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
            membership.User.TenantId == tenantId && membership.User.IsActive && membership.User.DisabledAt == null &&
            membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);

    public async Task CompleteOutcomeNotificationAsync(Guid tenantId, Guid actionId, Guid leaseId, CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var instanceId = await db.WorkflowActions.AsNoTracking().Where(action =>
                action.Id == actionId && action.TenantId == tenantId &&
                (action.NodeType == "email-outcome" || action.NodeType == "email-notification"))
            .Select(action => (Guid?)action.WorkflowInstanceId).SingleOrDefaultAsync(token);
        if (instanceId is null) return;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var instance = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "Id" = {instanceId.Value} AND "TenantId" = {tenantId}
                FOR UPDATE
                """).SingleOrDefaultAsync(token);
            var action = await db.WorkflowActions.SingleOrDefaultAsync(item => item.Id == actionId &&
                item.TenantId == tenantId && (item.NodeType == "email-outcome" || item.NodeType == "email-notification"), token);
            if (instance is null || action is null ||
                action.Status != WorkflowActionStatus.Processing || action.LeaseId != leaseId)
            {
                await transaction.RollbackAsync(token);
                return;
            }
            action.Status = WorkflowActionStatus.Completed;
            action.ProcessedAt = DateTimeOffset.UtcNow;
            action.LastError = instance.Status is WorkflowInstanceStatus.Running or WorkflowInstanceStatus.Completed
                ? null : "Skipped because the workflow ended before notification delivery.";
            action.LeaseId = null;
            action.RetryAt = null;
            action.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        });
    }

    public async Task SuppressOutcomeNotificationAsync(Guid tenantId, Guid actionId, Guid leaseId, string reason, CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        await db.WorkflowActions.Where(action => action.Id == actionId && action.TenantId == tenantId &&
                (action.NodeType == "email-outcome" || action.NodeType == "email-notification") &&
                action.Status == WorkflowActionStatus.Processing && action.LeaseId == leaseId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(action => action.Status, WorkflowActionStatus.Completed)
                .SetProperty(action => action.LeaseId, (Guid?)null)
                .SetProperty(action => action.RetryAt, (DateTimeOffset?)null)
                .SetProperty(action => action.ProcessedAt, DateTimeOffset.UtcNow)
                .SetProperty(action => action.LastError, reason.Length <= 500 ? reason : reason[..500])
                .SetProperty(action => action.UpdatedAt, DateTimeOffset.UtcNow), token);
    }

    public async Task CompleteActionAsync(Guid tenantId, Guid actionId, Guid leaseId, CancellationToken token,
        string? connectorResponseJson = null)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var actionInfo = await db.WorkflowActions.AsNoTracking()
            .Where(x => x.Id == actionId && x.TenantId == tenantId)
            .Select(x => new { x.WorkflowInstanceId })
            .SingleOrDefaultAsync(token);
        if (actionInfo is null) return;

        var pinnedDefinition = await db.WorkflowInstances.AsNoTracking()
            .Where(x => x.Id == actionInfo.WorkflowInstanceId && x.TenantId == tenantId)
            .Select(x => x.WorkflowDefinitionJson).SingleOrDefaultAsync(token);
        if (pinnedDefinition is null)
        {
            var workflowId = await db.WorkflowInstances.AsNoTracking()
                .Where(x => x.Id == actionInfo.WorkflowInstanceId && x.TenantId == tenantId)
                .Select(x => x.WorkflowId).SingleOrDefaultAsync(token);
            pinnedDefinition = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.Id == workflowId && x.TenantId == tenantId)
                .Select(x => x.DefinitionJson).SingleOrDefaultAsync(token)
                ?? throw new InvalidOperationException("The workflow definition for this action no longer exists.");
        }

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var instance = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "Id" = {actionInfo.WorkflowInstanceId} AND "TenantId" = {tenantId}
                FOR UPDATE
                """).SingleOrDefaultAsync(token);
            if (instance is null)
            {
                await transaction.RollbackAsync(token);
                return;
            }
            var action = await db.WorkflowActions.SingleOrDefaultAsync(
                x => x.Id == actionId && x.TenantId == tenantId, token);
            if (action is null || action.Status != WorkflowActionStatus.Processing || action.LeaseId != leaseId)
            {
                await transaction.RollbackAsync(token);
                return;
            }

            if (instance.Status != WorkflowInstanceStatus.Running)
            {
                action.Status = WorkflowActionStatus.Failed;
                action.LastError = "Workflow is no longer running.";
                action.LeaseId = null;
                action.RetryAt = null;
                action.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return;
            }
            var record = await db.Records.AsNoTracking().SingleOrDefaultAsync(
                x => x.Id == instance.RecordId && x.TenantId == tenantId, token)
                ?? throw new InvalidOperationException("The record for this workflow action no longer exists.");
            var graph = WorkflowGraphInterpreter.Parse(instance.WorkflowDefinitionJson ?? pinnedDefinition);
            var continuationData = graph.HasDataUpdateNodes
                ? record.DataJson
                : instance.TriggerDataJson ?? record.DataJson;
            var execution = graph.ContinueAction(tenantId, action.NodeId, continuationData,
                action.ExecutionContextJson, instance.ExecutionStateJson, connectorResponseJson);
            await EnsureResolvedAssigneesActiveAsync(tenantId, instance.WorkflowId, execution.Tasks, token);
            instance.ExecutionStateJson = execution.ExecutionStateJson;
            var now = DateTimeOffset.UtcNow;
            action.Status = WorkflowActionStatus.Completed;
            action.ProcessedAt = now;
            action.LastError = null;
            action.LeaseId = null;
            action.UpdatedAt = now;
            foreach (var next in execution.Tasks)
                db.WorkflowTasks.Add(new BuilderWorkflowTask
                {
                    WorkflowInstanceId = instance.Id,
                    TenantId = tenantId,
                    Name = next.Name,
                    AssignedTo = next.AssignedTo,
                    DueAt = next.DueAt,
                    EscalateAt = next.EscalateAt,
                    EscalateTo = next.EscalateTo,
                    BranchKey = next.BranchKey,
                    JoinKey = next.JoinKey,
                    ExecutionContextJson = next.ExecutionContextJson,
                    Activated = true
                });
            QueueApprovalWaitingEmails(db, instance, graph, execution.Tasks);
            AddPlannedActions(db, tenantId, instance.Id, execution.Actions);
            instance.Status = WorkflowInstanceStatus.Running;
            instance.CurrentState = execution.Actions.FirstOrDefault()?.NodeId
                ?? execution.Tasks.FirstOrDefault()?.BranchKey
                ?? (execution.WaitingAtJoin ? "Waiting at parallel join" : action.NodeId);
            instance.Version++;
            instance.UpdatedAt = now;
            await db.SaveChangesAsync(token);
            await FinalizeResumedGraphExecutionAsync(db, instance, execution, token);
            await transaction.CommitAsync(token);
        });
    }

    public async Task<bool> RetryActionAsync(Guid tenantId, Guid actionId, Guid leaseId, CancellationToken token)
    {
        await using var db = await factory.CreateForWorkerAsync(tenantId, token);
        var instanceId = await db.WorkflowActions.AsNoTracking()
            .Where(x => x.Id == actionId && x.TenantId == tenantId)
            .Select(x => (Guid?)x.WorkflowInstanceId).SingleOrDefaultAsync(token);
        if (instanceId is null) return false;
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var instance = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "Id" = {instanceId.Value} AND "TenantId" = {tenantId}
                FOR UPDATE
                """).SingleOrDefaultAsync(token);
            var action = await db.WorkflowActions.SingleOrDefaultAsync(
                x => x.Id == actionId && x.TenantId == tenantId, token);
            var isOutcomeEmail = action?.NodeType is "email-outcome" or "email-notification";
            if (instance is null || action is null ||
                instance.Status != WorkflowInstanceStatus.Running && !(isOutcomeEmail && instance.Status == WorkflowInstanceStatus.Completed) ||
                action.Status != WorkflowActionStatus.Processing || action.LeaseId != leaseId)
            {
                await transaction.RollbackAsync(token);
                return false;
            }
            var now = DateTimeOffset.UtcNow;
            action.LastError = WorkflowActionFailureSummary.For(action.NodeType);
            action.LeaseId = null;
            action.UpdatedAt = now;
            var failed = action.Attempts >= 8;
            action.Status = failed ? WorkflowActionStatus.Failed : WorkflowActionStatus.Pending;
            action.RetryAt = failed ? null : now.AddSeconds(Math.Min(900, 15 * (1 << Math.Min(action.Attempts - 1, 6))));
            if (failed)
            {
                if (isOutcomeEmail)
                {
                    await db.SaveChangesAsync(token);
                    await transaction.CommitAsync(token);
                    return true;
                }
                instance.Status = WorkflowInstanceStatus.Failed;
                instance.LastError = action.LastError;
                instance.Version++;
                instance.UpdatedAt = now;
                await db.WorkflowActions.Where(x => x.WorkflowInstanceId == instance.Id && x.Id != action.Id &&
                    (x.Status == WorkflowActionStatus.Pending || x.Status == WorkflowActionStatus.Processing))
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(x => x.Status, WorkflowActionStatus.Failed)
                        .SetProperty(x => x.LeaseId, (Guid?)null)
                        .SetProperty(x => x.LastError, "Cancelled because another workflow action failed.")
                        .SetProperty(x => x.UpdatedAt, now), token);
                var pendingTasks = await db.WorkflowTasks.Where(x => x.WorkflowInstanceId == instance.Id && !x.Completed)
                    .ToListAsync(token);
                foreach (var task in pendingTasks)
                {
                    task.Completed = true;
                    task.CompletedAt = now;
                    task.LastError = "Cancelled because a workflow action failed.";
                    task.DecisionOutcome = "cancelled";
                    task.DecisionComment = null;
                    task.DecidedByUserId = null;
                    task.Version++;
                    task.UpdatedAt = now;
                }
            }
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return true;
        });
    }

    public async Task<List<WorkflowFailedAction>> FailedActions(Guid tenantId, Guid instanceId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        await using var db = await factory.CreateAsync(tenantId, token);
        var instance = await db.WorkflowInstances.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == instanceId && x.TenantId == tenantId, token);
        if (instance is null) throw new KeyNotFoundException("Workflow instance was not found.");
        await EnsureWorkflowManager(tenantId, instance.WorkflowId, user, token);
        if (instance.Status is not (WorkflowInstanceStatus.Failed or WorkflowInstanceStatus.Running or WorkflowInstanceStatus.Completed)) return [];
        return await db.WorkflowActions.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.WorkflowInstanceId == instanceId &&
                x.Status == WorkflowActionStatus.Failed && x.Attempts >= 8 &&
                (instance.Status == WorkflowInstanceStatus.Failed &&
                    (x.NodeType == "email" || x.NodeType == "alert" || x.NodeType == "connector" || x.NodeType == "delay") ||
                (instance.Status == WorkflowInstanceStatus.Running || instance.Status == WorkflowInstanceStatus.Completed) &&
                    (x.NodeType == "email-outcome" || x.NodeType == "email-notification")) &&
                x.LastError != "Cancelled because another workflow action failed.")
            .OrderByDescending(x => x.UpdatedAt)
            .Select(x => new WorkflowFailedAction(x.Id, x.NodeId, x.NodeType, x.Attempts, x.UpdatedAt,
                WorkflowActionFailureSummary.For(x.NodeType)))
            .ToListAsync(token);
    }

    public async Task<List<WorkflowFailedApplicationAction>> FailedApplicationActions(Guid tenantId,
        Guid applicationId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == applicationId && x.TenantId == tenantId, token);
        if (application is null) throw new KeyNotFoundException("Application was not found.");
        if (!ApplicationEditingPolicy.CanEdit(user, application)) throw new UnauthorizedAccessException();

        var workflows = await metadata.Workflows.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId)
            .Select(x => new { x.Id, x.Name }).ToListAsync(token);
        if (workflows.Count == 0) return [];
        var names = workflows.ToDictionary(x => x.Id, x => x.Name);
        var workflowIds = names.Keys.ToArray();
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var instances = await runtime.WorkflowInstances.AsNoTracking()
            .Where(x => x.TenantId == tenantId && workflowIds.Contains(x.WorkflowId) &&
                (x.Status == WorkflowInstanceStatus.Failed ||
                    (x.Status == WorkflowInstanceStatus.Running || x.Status == WorkflowInstanceStatus.Completed) &&
                    runtime.WorkflowActions.Any(action => action.TenantId == tenantId && action.WorkflowInstanceId == x.Id &&
                        (action.NodeType == "email-outcome" || action.NodeType == "email-notification") &&
                        action.Status == WorkflowActionStatus.Failed)))
            .Select(x => new { x.Id, x.WorkflowId, x.Status }).ToListAsync(token);
        if (instances.Count == 0) return [];
        var instanceIds = instances.Select(x => x.Id).ToArray();
        var instanceWorkflows = instances.ToDictionary(x => x.Id, x => x.WorkflowId);
        var actions = await runtime.WorkflowActions.AsNoTracking()
            .Where(x => x.TenantId == tenantId && instanceIds.Contains(x.WorkflowInstanceId) &&
                x.Status == WorkflowActionStatus.Failed && x.Attempts >= 8 &&
                (x.NodeType == "email" || x.NodeType == "alert" || x.NodeType == "connector" || x.NodeType == "delay" ||
                 (x.NodeType == "email-outcome" || x.NodeType == "email-notification")) &&
                x.LastError != "Cancelled because another workflow action failed.")
            .OrderByDescending(x => x.UpdatedAt).Take(100)
            .Select(x => new { x.Id, x.WorkflowInstanceId, x.NodeId, x.NodeType, x.Attempts, FailedAt = x.UpdatedAt })
            .ToListAsync(token);
        return actions.Select(action =>
        {
            var workflowId = instanceWorkflows[action.WorkflowInstanceId];
            return new WorkflowFailedApplicationAction(action.Id, action.WorkflowInstanceId, workflowId,
                names[workflowId], action.NodeId, action.NodeType, action.Attempts, action.FailedAt,
                WorkflowActionFailureSummary.For(action.NodeType));
        }).ToList();
    }

    public async Task<bool> RetryFailedApplicationAction(Guid tenantId, Guid applicationId, Guid instanceId,
        Guid actionId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == applicationId && x.TenantId == tenantId, token);
        if (application is null) return false;
        if (!ApplicationEditingPolicy.CanEdit(user, application)) throw new UnauthorizedAccessException();

        Guid? workflowId;
        await using (var runtime = await factory.CreateAsync(tenantId, token))
            workflowId = await runtime.WorkflowInstances.AsNoTracking()
                .Where(x => x.Id == instanceId && x.TenantId == tenantId)
                .Select(x => (Guid?)x.WorkflowId).SingleOrDefaultAsync(token);
        if (workflowId is null || !await metadata.Workflows.AsNoTracking().AnyAsync(x =>
                x.Id == workflowId && x.TenantId == tenantId && x.ApplicationId == applicationId, token))
            return false;
        return await RetryFailedAction(tenantId, instanceId, actionId, token);
    }

    public async Task<bool> RetryFailedAction(Guid tenantId, Guid instanceId, Guid actionId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        await using var db = await factory.CreateAsync(tenantId, token);
        var instance = await db.WorkflowInstances.SingleOrDefaultAsync(
            x => x.Id == instanceId && x.TenantId == tenantId, token);
        if (instance is null) return false;
        await EnsureWorkflowManager(tenantId, instance.WorkflowId, user, token);
        var strategy = db.Database.CreateExecutionStrategy();
        var retried = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var currentInstance = await db.WorkflowInstances.SingleOrDefaultAsync(
                x => x.Id == instanceId && x.TenantId == tenantId, token);
            var action = await db.WorkflowActions.SingleOrDefaultAsync(x => x.Id == actionId &&
                x.WorkflowInstanceId == instanceId && x.TenantId == tenantId, token);
            var isOutcomeEmail = (action?.NodeType == "email-outcome" || action?.NodeType == "email-notification") &&
                currentInstance is not null &&
                (currentInstance.Status == WorkflowInstanceStatus.Running ||
                 currentInstance.Status == WorkflowInstanceStatus.Completed);
            if (currentInstance is null || action is null ||
                currentInstance.Status != WorkflowInstanceStatus.Failed && !isOutcomeEmail ||
                action.Status != WorkflowActionStatus.Failed || action.Attempts < 8 ||
                action.NodeType is not ("email" or "alert" or "connector" or "delay" or "email-outcome" or "email-notification") ||
                action.LastError == "Cancelled because another workflow action failed.")
            {
                await transaction.RollbackAsync(token);
                return false;
            }

            var now = DateTimeOffset.UtcNow;
            action.Status = WorkflowActionStatus.Pending;
            action.Attempts = 0;
            action.RetryAt = now;
            action.ProcessedAt = null;
            action.LeaseId = null;
            action.LastError = null;
            action.Version++;
            action.UpdatedAt = now;

            // A permanent action failure stops the whole graph and marks its
            // still-pending/processing sibling actions and approval tasks as
            // cancelled. Restore only those rows when an operator retries the
            // failed action so parallel branches can still reach their join.
            if (isOutcomeEmail)
            {
                await db.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return true;
            }

            var cancelledActions = await db.WorkflowActions.Where(sibling =>
                sibling.TenantId == tenantId && sibling.WorkflowInstanceId == instanceId && sibling.Id != action.Id &&
                sibling.Status == WorkflowActionStatus.Failed &&
                sibling.LastError == "Cancelled because another workflow action failed.").ToListAsync(token);
            foreach (var sibling in cancelledActions)
            {
                sibling.Status = WorkflowActionStatus.Pending;
                sibling.Attempts = 0;
                sibling.RetryAt = now;
                sibling.ProcessedAt = null;
                sibling.LeaseId = null;
                sibling.LastError = null;
                sibling.Version++;
                sibling.UpdatedAt = now;
            }

            var cancelledTasks = await db.WorkflowTasks.Where(sibling => sibling.TenantId == tenantId &&
                sibling.WorkflowInstanceId == instanceId && sibling.Completed &&
                sibling.LastError == "Cancelled because a workflow action failed.").ToListAsync(token);
            foreach (var sibling in cancelledTasks)
            {
                sibling.Completed = false;
                sibling.CompletedAt = null;
                sibling.LastError = null;
                sibling.DecisionOutcome = null;
                sibling.DecisionComment = null;
                sibling.DecidedByUserId = null;
                sibling.NotificationLeaseId = null;
                sibling.NotificationLeaseAt = null;
                sibling.NotificationRetryAt = null;
                sibling.NotificationLastError = null;
                sibling.Version++;
                sibling.UpdatedAt = now;
            }

            currentInstance.Status = WorkflowInstanceStatus.Running;
            currentInstance.CurrentState = action.NodeId;
            currentInstance.LastError = null;
            currentInstance.NextWakeAt = null;
            currentInstance.RecoveryAttempts = 0;
            currentInstance.Version++;
            currentInstance.UpdatedAt = now;
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return true;
        });

        if (retried)
            await WriteAudit(tenantId, "workflow.action.retry-requested", instanceId,
                new { actionId }, user, token);
        return retried;
    }

    public async Task<List<WorkflowFailedTriggerEvent>> FailedTriggerEvents(Guid tenantId, Guid applicationId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == applicationId && x.TenantId == tenantId, token);
        if (application is null) throw new KeyNotFoundException("Application was not found.");
        if (!ApplicationEditingPolicy.CanEdit(user, application)) throw new UnauthorizedAccessException();

        var workflows = await metadata.Workflows.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.Status == DefinitionStatus.Published)
            .Select(x => new { x.Id, x.Name }).ToListAsync(token);
        if (workflows.Count == 0) return [];
        var workflowNames = workflows.ToDictionary(x => x.Id, x => x.Name);
        var workflowIds = workflowNames.Keys.ToArray();
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var events = await runtime.WorkflowTriggerOutbox.AsNoTracking()
            .Where(x => x.TenantId == tenantId && workflowIds.Contains(x.WorkflowId) &&
                x.Status == WorkflowActionStatus.Failed && x.Attempts >= 8)
            .OrderByDescending(x => x.UpdatedAt).Take(100)
            .Select(x => new { x.Id, x.WorkflowId, x.RecordId, x.EventName, x.Attempts, FailedAt = x.UpdatedAt })
            .ToListAsync(token);
        return events.Select(x => new WorkflowFailedTriggerEvent(x.Id, x.WorkflowId,
            workflowNames[x.WorkflowId], x.RecordId, x.EventName, x.Attempts, x.FailedAt)).ToList();
    }

    public async Task<bool> RetryFailedTriggerEvent(Guid tenantId, Guid applicationId, Guid eventId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var application = await metadata.Applications.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == applicationId && x.TenantId == tenantId, token);
        if (application is null) return false;
        if (!ApplicationEditingPolicy.CanEdit(user, application)) throw new UnauthorizedAccessException();

        await using var runtime = await factory.CreateAsync(tenantId, token);
        var triggerEvent = await runtime.WorkflowTriggerOutbox.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == eventId && x.TenantId == tenantId, token);
        if (triggerEvent is null || triggerEvent.Status != WorkflowActionStatus.Failed || triggerEvent.Attempts < 8) return false;
        var workflow = await metadata.Workflows.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == triggerEvent.WorkflowId && x.TenantId == tenantId && x.ApplicationId == applicationId &&
            x.Status == DefinitionStatus.Published, token);
        if (workflow is null) return false;
        try
        {
            if (!WorkflowGraphInterpreter.MatchesRecordEvent(triggerEvent.WorkflowDefinitionJson ?? workflow.DefinitionJson,
                    triggerEvent.EventName, triggerEvent.ObjectId)) return false;
        }
        catch (Exception exception) when (exception is ArgumentException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return false;
        }

        var strategy = runtime.Database.CreateExecutionStrategy();
        var retried = await strategy.ExecuteAsync(async () =>
        {
            runtime.ChangeTracker.Clear();
            await using var transaction = await runtime.Database.BeginTransactionAsync(token);
            var row = await runtime.WorkflowTriggerOutbox.SingleOrDefaultAsync(
                x => x.Id == eventId && x.TenantId == tenantId, token);
            if (row is null || row.Status != WorkflowActionStatus.Failed || row.Attempts < 8)
            {
                await transaction.RollbackAsync(token);
                return false;
            }
            var now = DateTimeOffset.UtcNow;
            row.Status = WorkflowActionStatus.Pending;
            row.Attempts = 0;
            row.RetryAt = now;
            row.ProcessedAt = null;
            row.LeaseId = null;
            row.LastError = null;
            row.Version++;
            row.UpdatedAt = now;
            await runtime.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return true;
        });
        if (retried)
            await audit.Record(new CreateAuditEventRequest(tenantId, "workflow.trigger.retry-requested",
                "workflow-trigger-event", eventId, System.Text.Json.JsonSerializer.Serialize(new { applicationId, workflowId = workflow.Id, eventId, previousAttempts = triggerEvent.Attempts })),
                user, accessor.HttpContext?.TraceIdentifier, token);
        return retried;
    }

    public async Task<List<WorkflowInstanceSummary>> List(Guid tenantId, CancellationToken t)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();

        await using var db = await factory.CreateAsync(tenantId, t);

        var instances = await db.WorkflowInstances.AsNoTracking().Where(x => x.TenantId == tenantId)
            .OrderByDescending(x => x.CreatedAt).Take(500)
            .Select(x => new
            {
                x.Id, x.TenantId, x.WorkflowId, x.RecordId, x.Status, x.CurrentState, x.CreatedAt
            })
            .ToListAsync(t);

        var allowed = await AccessibleInstances(tenantId, instances.Select(x => (x.Id, x.WorkflowId, x.RecordId)), db, user, t);
        var visible = instances.Where(x => allowed.Contains(x.Id)).ToArray();
        if (visible.Length == 0) return [];

        var visibleIds = visible.Select(x => x.Id).ToArray();
        var instanceTasks = await db.WorkflowTasks.AsNoTracking()
            .Where(task => task.TenantId == tenantId && visibleIds.Contains(task.WorkflowInstanceId) &&
                (!task.Completed || task.DecisionOutcome == "approved" || task.DecisionOutcome == "rejected" ||
                 task.DecisionOutcome == "returned"))
            .OrderBy(task => task.Completed)
            .ThenByDescending(task => task.CreatedAt)
            .Take(10_000)
            .Select(task => new
            {
                task.WorkflowInstanceId, task.Id, task.Name, task.AssignedTo, task.Activated,
                task.DueAt, task.CreatedAt, task.Completed, task.DecisionOutcome, task.DecisionComment,
                task.DecidedByUserId, task.CompletedAt
            })
            .ToListAsync(t);
        var tasksByInstance = instanceTasks.GroupBy(item => item.WorkflowInstanceId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<WorkflowInstanceTaskSummary>)group.Select(item =>
                    new WorkflowInstanceTaskSummary(item.Id, item.Name, item.AssignedTo,
                        item.Activated, item.DueAt, item.CreatedAt, item.Completed,
                        item.DecisionOutcome, item.DecisionComment, item.DecidedByUserId, item.CompletedAt)).ToArray());
        return visible.Select(instance => new WorkflowInstanceSummary(instance.Id, instance.TenantId,
            instance.WorkflowId, instance.RecordId, instance.Status, instance.CurrentState, instance.CreatedAt,
            tasksByInstance.GetValueOrDefault(instance.Id, Array.Empty<WorkflowInstanceTaskSummary>()))).ToList();
    }

    public async Task<List<WorkflowHistoryEntry>> History(Guid tenantId, Guid instanceId, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var instance = await runtime.WorkflowInstances.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == instanceId && x.TenantId == tenantId, token);
        if (instance is null) throw new KeyNotFoundException("Workflow instance was not found.");
        var visibleInstances = await AccessibleInstances(tenantId, [(instance.Id, instance.WorkflowId, instance.RecordId)], runtime, user, token);
        if (!visibleInstances.Contains(instance.Id)) throw new UnauthorizedAccessException("The current user cannot view this workflow instance.");
        var record = await runtime.Records.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == instance.RecordId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Workflow record was not found.");
        await authorization.EnsureRecordAccess(tenantId, record.ObjectId, record.Id, "read", user, token);
        var history = await metadata.AuditEvents.AsNoTracking()
            .Where(x => x.TenantId == tenantId &&
                (x.ResourceType == "workflow" || x.ResourceType == "purchase-approval") &&
                x.ResourceId == instanceId)
            .OrderByDescending(x => x.CreatedAt).Take(200)
            .Select(x => new WorkflowHistoryEntry(x.Id, x.EventType, x.ActorId, x.CreatedAt, x.DataJson))
            .ToListAsync(token);
        var auditedTaskIds = history.Where(item => item.EventType is "workflow.task.completed" or "workflow.task.failed" or "workflow.task.cancelled")
            .Select(item => ReadTaskId(item.DataJson)).Where(id => id.HasValue).Select(id => id!.Value).ToHashSet();
        var workflowDefinition = instance.WorkflowDefinitionJson ?? await metadata.Workflows.IgnoreQueryFilters()
            .AsNoTracking().Where(workflow => workflow.Id == instance.WorkflowId && workflow.TenantId == tenantId)
            .Select(workflow => workflow.DefinitionJson).SingleOrDefaultAsync(token);
        var hasGraphDefinition = false;
        try
        {
            hasGraphDefinition = !string.IsNullOrWhiteSpace(workflowDefinition) &&
                WorkflowGraphInterpreter.HasGraph(workflowDefinition);
        }
        catch (System.Text.Json.JsonException) { }
        var durableTasks = await runtime.WorkflowTasks.AsNoTracking()
            .Where(task => task.TenantId == tenantId && task.WorkflowInstanceId == instanceId && task.Completed &&
                task.CompletedAt != null &&
                (hasGraphDefinition && (task.DecisionOutcome == "approved" || task.DecisionOutcome == "rejected" ||
                    task.DecisionOutcome == "returned") || task.DecisionOutcome == "failed" ||
                 task.DecisionOutcome == "cancelled" &&
                    (task.LastError == "Cancelled because the workflow instance was cancelled." ||
                     task.LastError == "Cancelled because a workflow action failed." ||
                     task.LastError == "Workflow task cancelled because another task failed or timed out." ||
                     task.LastError == "Cancelled because a parallel approver rejected this approval." ||
                     task.LastError == "Cancelled because a parallel approver returned this item for correction." ||
                     task.LastError == "Cancelled because another parallel approver completed the approval.")))
            .OrderByDescending(task => task.CompletedAt).Take(200)
            .Select(task => new
            {
                task.Id,
                task.Name,
                task.AssignedTo,
                task.DecisionOutcome,
                task.DecisionComment,
                task.DecidedByUserId,
                CompletedAt = task.CompletedAt!.Value
            })
            .ToListAsync(token);
        var recoveredDecisions = durableTasks.Where(task => !auditedTaskIds.Contains(task.Id))
            .Select(task => new WorkflowHistoryEntry(task.Id,
                task.DecisionOutcome switch
                {
                    "cancelled" => "workflow.task.cancelled",
                    "failed" => "workflow.task.failed",
                    _ => "workflow.task.completed"
                }, task.DecidedByUserId, task.CompletedAt, System.Text.Json.JsonSerializer.Serialize(new
                {
                    taskId = task.Id,
                    taskName = task.Name,
                    assignedTo = task.AssignedTo,
                    outcome = task.DecisionOutcome,
                    comment = task.DecisionComment,
                    recoveredFromTask = true
                })))
            .ToList();
        if (instance.Status == WorkflowInstanceStatus.Cancelled &&
            !history.Any(item => item.EventType == "workflow.cancelled"))
            recoveredDecisions.Add(new WorkflowHistoryEntry(instance.Id, "workflow.cancelled", null,
                instance.UpdatedAt, System.Text.Json.JsonSerializer.Serialize(new
                {
                    recordId = instance.RecordId,
                    recoveredFromRuntime = true
                })));
        if (instance.Status == WorkflowInstanceStatus.Failed &&
            !history.Any(item => item.EventType == "workflow.failed"))
            recoveredDecisions.Add(new WorkflowHistoryEntry(instance.Id, "workflow.failed", null,
                instance.UpdatedAt, System.Text.Json.JsonSerializer.Serialize(new
                {
                    currentState = instance.CurrentState,
                    recoveredFromRuntime = true
                })));
        return history.Concat(recoveredDecisions).OrderByDescending(item => item.CreatedAt).Take(200)
            .OrderBy(item => item.CreatedAt).ToList();
    }

    public async Task<List<WorkflowInboxTaskResponse>> Inbox(Guid tenantId, CancellationToken t)
    {
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        var identity = user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.Identity?.Name;
        await using var db = await factory.CreateAsync(tenantId, t);
        var privileged = BuilderRoleNames.IsSystemAdmin(user) || user.IsInRole(BuilderRoleNames.TenantAdmin);

        var delegatedPolicies = new List<(Guid ApplicationId, string Assignee)>();
        if (!privileged && Guid.TryParse(identity, out var delegateUserId))
        {
            var now = DateTimeOffset.UtcNow;
            delegatedPolicies = await metadata.WorkflowDelegations.AsNoTracking().Where(d => d.TenantId == tenantId &&
                d.DelegateUserId == delegateUserId && d.IsActive && d.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                d.StartsAt <= now && d.EndsAt >= now &&
                (d.DelegatorUserId == null
                    ? d.DelegatorRole != null && metadata.ApplicationRoles.Any(role => role.TenantId == tenantId &&
                        role.Key.ToLower() == d.DelegatorRole.ToLower() && role.IsActive &&
                        role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        (metadata.ApplicationMemberships.Any(m => m.TenantId == tenantId && m.ApplicationId == d.ApplicationId &&
                             m.Role.ToLower() == role.Key.ToLower() && m.IsActive &&
                             m.RecordState == SorteFederation.GlobalEnums.RecordState.Active && m.User.IsActive &&
                             m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active) ||
                         metadata.GroupRoleAssignments.Any(assignment => assignment.TenantId == tenantId &&
                             assignment.ApplicationId == d.ApplicationId && assignment.RoleId == role.Id && assignment.IsActive &&
                             assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active && assignment.Group.IsActive &&
                             assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                             metadata.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                                 member.GroupId == assignment.GroupId && member.IsActive &&
                                 member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.IsActive &&
                                 member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))))
                    : metadata.ApplicationMemberships.Any(m => m.TenantId == tenantId && m.ApplicationId == d.ApplicationId &&
                        m.UserId == d.DelegatorUserId && m.IsActive && m.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        m.User.IsActive && m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active)) &&
                metadata.ApplicationMemberships.Any(m => m.TenantId == tenantId && m.ApplicationId == d.ApplicationId &&
                    m.UserId == delegateUserId && m.IsActive && m.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                    m.User.IsActive && m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))
                .Select(d => new ValueTuple<Guid, string>(d.ApplicationId, d.DelegatorRole ?? d.DelegatorUserId!.Value.ToString("D"))).ToListAsync(t);
        }

        var delegatedAssignees = delegatedPolicies.Select(x => x.Assignee.ToLowerInvariant()).Distinct().ToArray();
        var delegatedApplications = delegatedPolicies.Select(x => x.Item1).Distinct().ToArray();
        var delegatedWorkflowIds = delegatedApplications.Length == 0
            ? Array.Empty<Guid>()
            : await metadata.Workflows.AsNoTracking().Where(x => x.TenantId == tenantId && delegatedApplications.Contains(x.ApplicationId))
                .Select(x => x.Id).ToArrayAsync(t);
        var activeTasks = db.WorkflowTasks.AsNoTracking()
            .Where(x => x.TenantId == tenantId && !x.Completed && x.Activated &&
                x.WorkflowInstance.Status == WorkflowInstanceStatus.Running);
        IQueryable<BuilderWorkflowTask> taskQuery = activeTasks.Where(x => false);
        if (!privileged)
        {
            if (!string.IsNullOrWhiteSpace(identity))
                taskQuery = taskQuery.Union(activeTasks.Where(x => x.AssignedTo != null &&
                    x.AssignedTo.ToLower() == identity.ToLower()));
            if (delegatedWorkflowIds.Length > 0 && delegatedAssignees.Length > 0)
                taskQuery = taskQuery.Union(activeTasks.Where(x => x.AssignedTo != null &&
                    delegatedWorkflowIds.Contains(x.WorkflowInstance.WorkflowId) &&
                    delegatedAssignees.Contains(x.AssignedTo.ToLower())));

            if (Guid.TryParse(identity, out var taskUserId))
            {
                var assignedRoles = await metadata.ApplicationMemberships.IgnoreQueryFilters().AsNoTracking()
                    .Where(membership => membership.TenantId == tenantId && membership.UserId == taskUserId &&
                        membership.IsActive && membership.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        membership.User.IsActive && membership.User.DisabledAt == null &&
                        membership.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        metadata.ApplicationRoles.Any(role => role.TenantId == tenantId &&
                            role.Key.ToLower() == membership.Role.ToLower() && role.IsActive &&
                            role.RecordState == SorteFederation.GlobalEnums.RecordState.Active))
                    .Select(membership => new { membership.ApplicationId, membership.Role })
                    .ToListAsync(t);
                var groupAssignedRoles = await metadata.GroupRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                    .Where(assignment => assignment.TenantId == tenantId && assignment.IsActive &&
                        assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        assignment.Role.TenantId == tenantId && assignment.Role.IsActive &&
                        assignment.Role.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        assignment.Group.TenantId == tenantId && assignment.Group.IsActive &&
                        assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                        metadata.UserGroupMemberships.IgnoreQueryFilters().Any(member =>
                            member.TenantId == tenantId && member.GroupId == assignment.GroupId &&
                            member.UserId == taskUserId && member.IsActive &&
                            member.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                            member.User.IsActive && member.User.DisabledAt == null &&
                            member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active))
                    .Select(assignment => new { assignment.ApplicationId, Role = assignment.Role.Key })
                    .ToListAsync(t);
                var roleAssignmentsByApplication = assignedRoles.Concat(groupAssignedRoles)
                    .GroupBy(assignment => assignment.ApplicationId)
                    .ToDictionary(group => group.Key, group => group.Select(assignment => assignment.Role.ToLowerInvariant())
                        .Distinct().ToArray());
                foreach (var (applicationId, applicationRoles) in roleAssignmentsByApplication)
                {
                    var applicationWorkflowIds = await metadata.Workflows.AsNoTracking()
                        .Where(workflow => workflow.TenantId == tenantId && workflow.ApplicationId == applicationId)
                        .Select(workflow => workflow.Id).ToArrayAsync(t);
                    if (applicationWorkflowIds.Length == 0) continue;
                    taskQuery = taskQuery.Union(activeTasks.Where(x => x.AssignedTo != null &&
                        applicationWorkflowIds.Contains(x.WorkflowInstance.WorkflowId) &&
                        applicationRoles.Contains(x.AssignedTo.ToLower())));
                }
            }
        }
        else taskQuery = activeTasks;
        var tasks = await taskQuery.OrderBy(x => x.DueAt ?? x.CreatedAt).Take(500).ToListAsync(t);
        var taskInstanceIds = tasks.Select(task => task.WorkflowInstanceId).Distinct().ToArray();
        var instances = await db.WorkflowInstances.AsNoTracking()
            .Where(instance => taskInstanceIds.Contains(instance.Id) && instance.TenantId == tenantId)
            .ToDictionaryAsync(instance => instance.Id, t);
        var taskContexts = tasks.Where(task => instances.ContainsKey(task.WorkflowInstanceId))
            .Select(task => (Task: task, Instance: instances[task.WorkflowInstanceId])).ToArray();
        var allowed = await AccessibleInstances(tenantId, taskContexts.Select(x =>
            (x.Instance.Id, x.Instance.WorkflowId, x.Instance.RecordId)), db, user, t);
        var visibleTasks = taskContexts.Where(item => allowed.Contains(item.Instance.Id)).ToArray();
        var workflowIds = visibleTasks.Select(item => item.Instance.WorkflowId).Distinct().ToArray();
        var workflows = await metadata.Workflows.AsNoTracking()
            .Where(workflow => workflowIds.Contains(workflow.Id) && workflow.TenantId == tenantId)
            .Select(workflow => new { workflow.Id, workflow.ApplicationId, workflow.Name, workflow.DefinitionJson })
            .ToDictionaryAsync(workflow => workflow.Id, t);
        var applicationIds = workflows.Values.Select(workflow => workflow.ApplicationId).Distinct().ToArray();
        var applicationNames = await metadata.Applications.AsNoTracking()
            .Where(application => applicationIds.Contains(application.Id) && application.TenantId == tenantId)
            .ToDictionaryAsync(application => application.Id, application => application.Name, t);
        var graphByDefinition = new Dictionary<string, WorkflowGraphInterpreter?>(StringComparer.Ordinal);
        var result = new List<WorkflowInboxTaskResponse>(visibleTasks.Length);
        foreach (var (task, instance) in visibleTasks)
        {
            if (!workflows.TryGetValue(instance.WorkflowId, out var workflow) ||
                !applicationNames.TryGetValue(workflow.ApplicationId, out var applicationName)) continue;
            var definition = instance.WorkflowDefinitionJson;
            if (string.IsNullOrWhiteSpace(definition))
                definition = await metadata.Workflows.AsNoTracking().Where(item => item.Id == workflow.Id)
                    .Select(item => item.DefinitionJson).SingleOrDefaultAsync(t);
            var graphKey = definition ?? string.Empty;
            if (!graphByDefinition.ContainsKey(graphKey))
            {
                try
                {
                    graphByDefinition[graphKey] = !string.IsNullOrWhiteSpace(definition) && WorkflowGraphInterpreter.HasGraph(definition)
                        ? WorkflowGraphInterpreter.Parse(definition)
                        : null;
                }
                catch (ArgumentException) { graphByDefinition[graphKey] = null; }
                catch (JsonException) { graphByDefinition[graphKey] = null; }
            }
            var graph = graphByDefinition[graphKey];
            var isPurchaseApproval = workflow.DefinitionJson.Contains("\"purchaseApproval\"", StringComparison.Ordinal);
            var isApprovalTask = isPurchaseApproval || graph?.IsApprovalNode(task.BranchKey ?? string.Empty) == true;
            result.Add(new WorkflowInboxTaskResponse(task.Id, tenantId, task.WorkflowInstanceId,
                workflow.Id, workflow.ApplicationId, applicationName, workflow.Name,
                instance.RecordId, task.Name, task.AssignedTo, task.Completed,
                task.Activated, task.DueAt, task.CreatedAt, isApprovalTask,
                isApprovalTask && !isPurchaseApproval && graph?.HasApprovalOutcome(task.BranchKey ?? string.Empty, "returned") == true,
                isPurchaseApproval));
        }
        return result;
    }

    private async Task<bool> IsActiveDelegate(Guid tenantId, Guid workflowId, string assignedTo,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        if (!Guid.TryParse(user.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub"), out var delegateUserId))
            return false;
        var applicationId = await metadata.Workflows.AsNoTracking().Where(x => x.Id == workflowId && x.TenantId == tenantId)
            .Select(x => (Guid?)x.ApplicationId).SingleOrDefaultAsync(token);
        if (applicationId is null) return false;
        if (user.HasClaim("builder_user", "true") &&
            (!Guid.TryParse(user.FindFirstValue("builder_application_id"), out var tokenAppId) || tokenAppId != applicationId.Value))
            return false;

        var now = DateTimeOffset.UtcNow;
        var sourceIsUser = Guid.TryParse(assignedTo, out var delegatorUserId);
        var delegateIsActive = await metadata.ApplicationMemberships.AnyAsync(m => m.TenantId == tenantId &&
            m.ApplicationId == applicationId && m.UserId == delegateUserId && m.IsActive &&
            m.RecordState == SorteFederation.GlobalEnums.RecordState.Active && m.User.IsActive &&
            m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
        if (!delegateIsActive) return false;

        if (sourceIsUser)
        {
            var delegatorIsActive = await metadata.ApplicationMemberships.AnyAsync(m => m.TenantId == tenantId &&
                m.ApplicationId == applicationId && m.UserId == delegatorUserId && m.IsActive &&
                m.RecordState == SorteFederation.GlobalEnums.RecordState.Active && m.User.IsActive &&
                m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
            if (!delegatorIsActive) return false;

            return await metadata.WorkflowDelegations.AnyAsync(d => d.TenantId == tenantId &&
                d.ApplicationId == applicationId && d.DelegateUserId == delegateUserId &&
                d.DelegatorUserId == delegatorUserId && d.DelegatorRole == null && d.IsActive &&
                d.RecordState == SorteFederation.GlobalEnums.RecordState.Active && d.StartsAt <= now && d.EndsAt >= now, token);
        }

        var role = await metadata.ApplicationRoles.AsNoTracking().SingleOrDefaultAsync(value =>
            value.TenantId == tenantId && value.Key.ToLower() == assignedTo.ToLower() && value.IsActive &&
            value.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
        if (role is null) return false;

        var roleHasActiveMembers = await metadata.ApplicationMemberships.AnyAsync(m => m.TenantId == tenantId &&
            m.ApplicationId == applicationId && m.Role.ToLower() == role.Key.ToLower() && m.IsActive &&
            m.RecordState == SorteFederation.GlobalEnums.RecordState.Active && m.User.IsActive &&
            m.User.DisabledAt == null && m.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
        if (!roleHasActiveMembers)
            roleHasActiveMembers = await metadata.GroupRoleAssignments.AnyAsync(assignment =>
                assignment.TenantId == tenantId && assignment.ApplicationId == applicationId &&
                assignment.RoleId == role.Id && assignment.IsActive &&
                assignment.RecordState == SorteFederation.GlobalEnums.RecordState.Active && assignment.Group.IsActive &&
                assignment.Group.RecordState == SorteFederation.GlobalEnums.RecordState.Active &&
                metadata.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                    member.GroupId == assignment.GroupId && member.IsActive &&
                    member.RecordState == SorteFederation.GlobalEnums.RecordState.Active && member.User.IsActive &&
                    member.User.DisabledAt == null && member.User.RecordState == SorteFederation.GlobalEnums.RecordState.Active), token);
        if (!roleHasActiveMembers) return false;

        return await metadata.WorkflowDelegations.AnyAsync(d => d.TenantId == tenantId &&
            d.ApplicationId == applicationId && d.DelegateUserId == delegateUserId &&
            d.DelegatorUserId == null && d.DelegatorRole != null &&
            d.DelegatorRole.ToLower() == role.Key.ToLower() && d.IsActive &&
            d.RecordState == SorteFederation.GlobalEnums.RecordState.Active && d.StartsAt <= now && d.EndsAt >= now, token);
    }

    private async Task<HashSet<Guid>> AccessibleInstances(Guid tenantId, IEnumerable<(Guid InstanceId, Guid WorkflowId, Guid RecordId)> source, TenantRuntimeDbContext runtime, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var rows = source.ToList();
        if (rows.Count == 0) return [];

        var workflowIds = rows.Select(x => x.WorkflowId).Distinct().ToArray();

        var recordIds = rows.Select(x => x.RecordId).Distinct().ToArray();

        var workflowApplications = await metadata.Workflows.AsNoTracking().Where(x => x.TenantId == tenantId && workflowIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.ApplicationId, token);

        var records = await runtime.Records.AsNoTracking().Where(x => x.TenantId == tenantId && recordIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.ObjectId, token);
        var objectIds = records.Values.Distinct().ToArray();

        var objectApplications = await metadata.Objects.AsNoTracking().Where(x => x.TenantId == tenantId && objectIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.ApplicationId, token);

        var allowed = new HashSet<Guid>();
        foreach (var row in rows)
        {
            if (!workflowApplications.TryGetValue(row.WorkflowId, out var workflowApplication) || !records.TryGetValue(row.RecordId, out var objectId) ||
               !objectApplications.TryGetValue(objectId, out var recordApplication) || recordApplication != workflowApplication) continue;
            try
            {
                await authorization.EnsureRecordAccess(tenantId, objectId, row.RecordId, "read", user, token); allowed.Add(row.InstanceId);
            }
            catch (UnauthorizedAccessException) { }
        }
        return allowed;
    }
    public async Task<bool> Cancel(Guid tenantId, Guid instanceId, CancellationToken t)
    {
        await using var db = await factory.CreateAsync(tenantId, t);
        var workflowId = await db.WorkflowInstances.AsNoTracking()
            .Where(x => x.Id == instanceId && x.TenantId == tenantId)
            .Select(x => (Guid?)x.WorkflowId).SingleOrDefaultAsync(t);
        if (workflowId is null) return false;
        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        await EnsureWorkflowManager(tenantId, workflowId.Value, user, t);

        var strategy = db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(t);
            var instance = await db.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "Id" = {instanceId} AND "TenantId" = {tenantId}
                FOR UPDATE
                """).SingleOrDefaultAsync(t);
            if (instance is null)
            {
                await transaction.RollbackAsync(t);
                return new WorkflowCancellationResult(false, false, Guid.Empty);
            }

            if (instance.Status != WorkflowInstanceStatus.Running)
            {
                await transaction.RollbackAsync(t);
                return new WorkflowCancellationResult(true, false, instance.RecordId);
            }

            var now = DateTimeOffset.UtcNow;
            instance.Status = WorkflowInstanceStatus.Cancelled;
            instance.UpdatedAt = now;
            instance.Version++;
            var pendingTasks = await db.WorkflowTasks.Where(x => x.WorkflowInstanceId == instanceId &&
                x.TenantId == tenantId && !x.Completed).ToListAsync(t);
            foreach (var task in pendingTasks)
            {
                task.Completed = true;
                task.CompletedAt = now;
                task.LastError = "Cancelled because the workflow instance was cancelled.";
                task.DecisionOutcome = "cancelled";
                task.DecisionComment = null;
                task.DecidedByUserId = null;
                task.Version++;
                task.UpdatedAt = now;
            }
            await db.WorkflowActions.Where(x => x.WorkflowInstanceId == instanceId && x.TenantId == tenantId &&
                    (x.Status == WorkflowActionStatus.Pending || x.Status == WorkflowActionStatus.Processing))
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, WorkflowActionStatus.Failed)
                    .SetProperty(x => x.LeaseId, (Guid?)null)
                    .SetProperty(x => x.RetryAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.LastError, "Cancelled because the workflow instance was cancelled.")
                    .SetProperty(x => x.UpdatedAt, now), t);
            await db.SaveChangesAsync(t);
            await transaction.CommitAsync(t);
            return new WorkflowCancellationResult(true, true, instance.RecordId,
                pendingTasks.Select(task => (task.Id, task.Name, task.AssignedTo)).ToArray());
        });

        if (result.Changed)
        {
            await WriteAudit(tenantId, "workflow.cancelled", instanceId, new { result.RecordId }, user, t);
            foreach (var task in result.CancelledTasks)
                await WriteAudit(tenantId, "workflow.task.cancelled", instanceId,
                    new { task.Id, task.Name, task.AssignedTo, outcome = "cancelled", reason = "workflow-cancelled" }, user, t);
        }
        return result.Found;
    }

    private sealed record WorkflowCancellationResult(bool Found, bool Changed, Guid RecordId,
        IReadOnlyList<(Guid Id, string Name, string? AssignedTo)> CancelledTasks)
    {
        public WorkflowCancellationResult(bool found, bool changed, Guid recordId)
            : this(found, changed, recordId, Array.Empty<(Guid Id, string Name, string? AssignedTo)>()) { }
    }

    private async Task EnsureWorkflowManager(Guid tenantId, Guid workflowId, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var workflow = await metadata.Workflows.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == workflowId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Workflow was not found for this tenant.");

        var application = await metadata.Applications.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == workflow.ApplicationId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Workflow application was not found for this tenant.");

        if (!ApplicationEditingPolicy.CanEdit(user, application))
            throw new UnauthorizedAccessException("Only a tenant administrator or application editor may manage workflow tasks and cancel workflow instances.");
    }

    public async Task<BuilderWorkflowInstance> Transition(TransitionWorkflowRequest r, CancellationToken t)
    {
        await using var db = await factory.CreateAsync(r.TenantId, t);

        var instance = await db.WorkflowInstances.SingleOrDefaultAsync(x => x.Id == r.InstanceId && x.TenantId == r.TenantId, t) ?? throw new KeyNotFoundException("Workflow instance was not found.");

        if (instance.Status != WorkflowInstanceStatus.Running) throw new InvalidOperationException("Workflow instance is not running.");

        var workflow = await metadata.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == instance.WorkflowId && x.TenantId == r.TenantId, t);

        var pinnedDefinition = instance.WorkflowDefinitionJson ?? workflow?.DefinitionJson;
        if (pinnedDefinition is not null && WorkflowGraphInterpreter.HasGraph(pinnedDefinition)) throw new InvalidOperationException("Visual workflows must advance through completion of their active designer task.");

        var record = await db.Records.AsNoTracking().SingleOrDefaultAsync(x => x.Id == instance.RecordId && x.TenantId == r.TenantId, t) ?? throw new KeyNotFoundException("Workflow record was not found.");

        var user = accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal();
        await authorization.EnsureObjectAccess(r.TenantId, record.ObjectId, "read", user, t);

        var transition = await metadata.WorkflowTransitions.AsNoTracking().SingleOrDefaultAsync(x => x.WorkflowId == instance.WorkflowId && x.TenantId == r.TenantId && x.FromState == instance.CurrentState && x.Action == r.Action, t) ?? throw new InvalidOperationException("The requested workflow transition is not allowed.");

        if (!await ConditionMatches(instance.RecordId, transition.ConditionJson, r.TenantId, db, t)) throw new InvalidOperationException("The workflow transition condition is not satisfied.");
        var fromState = instance.CurrentState;
        instance.CurrentState = transition.ToState;
        instance.Version++;
        instance.UpdatedAt = DateTimeOffset.UtcNow;
        db.WorkflowTasks.Add(new BuilderWorkflowTask
        {
            TenantId = r.TenantId,
            WorkflowInstanceId = instance.Id,
            Name = $"{transition.ToState} task"
        });

        await db.SaveChangesAsync(t);
        await WriteAudit(r.TenantId, "workflow.transitioned", instance.Id, new
        {
            fromState,
            toState = transition.ToState,
            r.Action,
            instance.RecordId
        }, user, t);
        return instance;

    }

    private static async Task<bool> ConditionMatches(Guid recordId, string? conditionJson, Guid tenant, TenantRuntimeDbContext db, CancellationToken t)
    {
        if (string.IsNullOrWhiteSpace(conditionJson)) return true;
        var record = await db.Records.AsNoTracking().SingleOrDefaultAsync(x => x.Id == recordId && x.TenantId == tenant, t);
        if (record is null) return false;
        using var condition = System.Text.Json.JsonDocument.Parse(conditionJson);
        using var data = System.Text.Json.JsonDocument.Parse(record.DataJson);
        return Evaluate(condition.RootElement, data.RootElement);
    }

    private static IReadOnlyList<string> TaskNames(string definitionJson)
    {
        var names = new List<string>();
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(definitionJson);
            if (document.RootElement.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var task in tasks.EnumerateArray())
                {
                    var name = task.ValueKind == System.Text.Json.JsonValueKind.String ? task.GetString() : task.ValueKind == System.Text.Json.JsonValueKind.Object && task.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name.Trim());
                }
        }
        catch (System.Text.Json.JsonException) { }
        return names.Count == 0 ? ["Initial task"] : names;
    }

    private sealed record TaskSpec(string Name, DateTimeOffset? DueAt, DateTimeOffset? EscalateAt, string? EscalateTo, string? BranchKey, string? DependsOn, string? JoinKey, int MaxRetries, string? AssignedTo);

    private static void AddLegacyTasks(BuilderWorkflowInstance instance, Guid tenantId, string definitionJson)
    {
        var specs = TaskSpecs(definitionJson);
        if (specs.Count == 0)
            throw new InvalidOperationException("The workflow has no executable graph or task steps.");

        foreach (var spec in specs)
            instance.Tasks.Add(new BuilderWorkflowTask
            {
                TenantId = tenantId,
                Name = spec.Name,
                AssignedTo = spec.AssignedTo,
                DueAt = spec.DueAt,
                EscalateAt = spec.EscalateAt,
                EscalateTo = spec.EscalateTo,
                BranchKey = spec.BranchKey,
                DependsOn = spec.DependsOn,
                JoinKey = spec.JoinKey,
                Activated = string.IsNullOrWhiteSpace(spec.DependsOn),
                MaxRetries = spec.MaxRetries
            });
    }

    private static IReadOnlyList<TaskSpec> TaskSpecs(string definitionJson)
    {
        var list = new List<TaskSpec>();
        using var document = System.Text.Json.JsonDocument.Parse(definitionJson);
        if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("tasks", out var tasks) ||
            tasks.ValueKind != System.Text.Json.JsonValueKind.Array)
            return list;

        foreach (var task in tasks.EnumerateArray())
        {
            if (task.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var taskName = task.GetString();
                if (string.IsNullOrWhiteSpace(taskName))
                    throw new ArgumentException("A saved workflow task name cannot be empty.");
                list.Add(new(taskName.Trim(), null, null, null, null, null, null, 3, null));
                continue;
            }

            if (task.ValueKind != System.Text.Json.JsonValueKind.Object ||
                !task.TryGetProperty("name", out var name) || name.ValueKind != System.Text.Json.JsonValueKind.String ||
                string.IsNullOrWhiteSpace(name.GetString()))
                throw new ArgumentException("A saved workflow task is malformed.");

            var dueAt = ParseTaskDate(task, "dueAt");
            var escalateAt = ParseTaskDate(task, "escalateAt");
            var maxRetries = 3;
            if (task.TryGetProperty("maxRetries", out var retries) &&
                (!retries.TryGetInt32(out maxRetries) || maxRetries is < 0 or > 20))
                throw new ArgumentException("Saved workflow task property 'maxRetries' must be an integer between 0 and 20.");

            list.Add(new(name.GetString()!.Trim(), dueAt, escalateAt,
                ReadOptionalTaskString(task, "escalateTo"), ReadOptionalTaskString(task, "branch"),
                ReadOptionalTaskString(task, "dependsOn"), ReadOptionalTaskString(task, "join"), maxRetries,
                ReadOptionalTaskString(task, "assignedTo")));
        }
        return list;
    }

    private static DateTimeOffset? ParseTaskDate(System.Text.Json.JsonElement task, string propertyName)
    {
        if (!task.TryGetProperty(propertyName, out var value) || value.ValueKind == System.Text.Json.JsonValueKind.Null)
            return null;
        if (value.ValueKind == System.Text.Json.JsonValueKind.String &&
            DateTimeOffset.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed))
            return parsed;
        throw new ArgumentException($"Saved workflow task property '{propertyName}' is not a valid ISO date and time.");
    }

    private static string? ReadOptionalTaskString(System.Text.Json.JsonElement task, string propertyName)
    {
        if (!task.TryGetProperty(propertyName, out var value) || value.ValueKind == System.Text.Json.JsonValueKind.Null)
            return null;
        if (value.ValueKind == System.Text.Json.JsonValueKind.String)
        {
            var text = value.GetString()?.Trim();
            if (propertyName == "dependsOn" && !string.IsNullOrWhiteSpace(text))
                return string.Join(",", text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            return text;
        }
        throw new ArgumentException($"Saved workflow task property '{propertyName}' must be text.");
    }

    private static bool Evaluate(System.Text.Json.JsonElement condition, System.Text.Json.JsonElement data)
    {
        if (condition.TryGetProperty("all", out var all) && all.ValueKind == System.Text.Json.JsonValueKind.Array)
            return all.EnumerateArray().All(x => Evaluate(x, data));

        if (condition.TryGetProperty("any", out var any) && any.ValueKind == System.Text.Json.JsonValueKind.Array)
            return any.EnumerateArray().Any(x => Evaluate(x, data));
        if (!condition.TryGetProperty("field", out var field) || !condition.TryGetProperty("operator", out var op) || !data.TryGetProperty(field.GetString() ?? string.Empty, out var actual)) return false;

        var expected = condition.TryGetProperty("value", out var value) ? value.ToString() : null; var text = actual.ToString();

        return op.GetString()?.ToLowerInvariant()
            switch
        {
            "eq" => string.Equals(text, expected, StringComparison.OrdinalIgnoreCase),
            "neq" => !string.Equals(text, expected, StringComparison.OrdinalIgnoreCase),
            "contains" => text.Contains(expected ?? string.Empty, StringComparison.OrdinalIgnoreCase),
            "gt" => decimal.TryParse(text, out var a) && decimal.TryParse(expected, out var b) && a > b,
            "gte" => decimal.TryParse(text, out var c) && decimal.TryParse(expected, out var d) && c >= d,
            "lt" => decimal.TryParse(text, out var e) && decimal.TryParse(expected, out var f) && e < f,
            "lte" => decimal.TryParse(text, out var g) && decimal.TryParse(expected, out var h) && g <= h,
            _ => false
        };
    }

    private async Task WriteAudit(
        Guid tenantId,
        string eventType,
        Guid resourceId,
        object data, System.Security.Claims.ClaimsPrincipal user,
        CancellationToken token)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(data);
        await audit.Record(new CreateAuditEventRequest(tenantId, eventType, "workflow", resourceId, json), user, accessor.HttpContext?.TraceIdentifier, token);
    }

    private static Guid? ReadTaskId(string? dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson)) return null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(dataJson);
            if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            foreach (var property in document.RootElement.EnumerateObject())
                if ((property.Name.Equals("taskId", StringComparison.OrdinalIgnoreCase) ||
                     property.Name.Equals("id", StringComparison.OrdinalIgnoreCase)) &&
                    property.Value.ValueKind == System.Text.Json.JsonValueKind.String &&
                    Guid.TryParse(property.Value.GetString(), out var taskId)) return taskId;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private sealed record TaskCompletionResult(bool Success, Guid InstanceId, object? AuditData);

    private async Task FinalizeResumedGraphExecutionAsync(TenantRuntimeDbContext db,
        BuilderWorkflowInstance instance, WorkflowGraphInterpreter.GraphExecutionResult execution,
        CancellationToken token)
    {
        var hasPendingTasks = await db.WorkflowTasks.AnyAsync(task => task.WorkflowInstanceId == instance.Id && !task.Completed, token);
        var hasPendingActions = await db.WorkflowActions.AnyAsync(action => action.WorkflowInstanceId == instance.Id &&
            action.NodeType != "email-notification" &&
            (action.Status == WorkflowActionStatus.Pending || action.Status == WorkflowActionStatus.Processing), token);
        if (hasPendingTasks || hasPendingActions)
        {
            instance.Status = WorkflowInstanceStatus.Running;
            if (execution.WaitingAtJoin && execution.Tasks.Count == 0 && execution.Actions.Count == 0)
                instance.CurrentState = "Waiting at parallel join";
        }
        else if (execution.ReachedEnd && !execution.WaitingAtJoin)
        {
            instance.Status = WorkflowInstanceStatus.Completed;
            instance.CurrentState = execution.Outcome ?? "Completed";
            await QueueApprovalOutcomeEmailAsync(db, instance, execution.Outcome, token);
        }
        else
        {
            instance.Status = WorkflowInstanceStatus.Failed;
            instance.LastError = execution.WaitingAtJoin
                ? "A parallel join is waiting, but no active branch remains to reach it."
                : "Workflow graph execution stopped without an active task, action, or end node.";
            instance.CurrentState = "Failed";
        }
        instance.UpdatedAt = DateTimeOffset.UtcNow;
        instance.Version++;
        await db.SaveChangesAsync(token);
    }

    private async Task QueueApprovalOutcomeEmailAsync(TenantRuntimeDbContext runtime,
        BuilderWorkflowInstance instance, string? outcome, CancellationToken token)
    {
        if (outcome is null || !(outcome.Equals("approved", StringComparison.OrdinalIgnoreCase) ||
                                 outcome.Equals("rejected", StringComparison.OrdinalIgnoreCase)) ||
            !Guid.TryParse(instance.CreatedByUserId, out var requesterId)) return;

        // Avoid repeating the final approval decision, while still sending the terminal
        // outcome if it differs from the last approval (for example, a later condition).
        var lastApprovalOutcome = await runtime.WorkflowTasks.AsNoTracking()
            .Where(task => task.TenantId == instance.TenantId && task.WorkflowInstanceId == instance.Id &&
                task.Completed && (task.DecisionOutcome == "approved" || task.DecisionOutcome == "rejected" ||
                    task.DecisionOutcome == "returned"))
            .OrderByDescending(task => task.CompletedAt)
            .Select(task => task.DecisionOutcome)
            .FirstOrDefaultAsync(token);
        if (string.Equals(lastApprovalOutcome, outcome, StringComparison.OrdinalIgnoreCase)) return;

        const string nodeId = "__requester-approval-outcome-email";
        if (await runtime.WorkflowActions.AnyAsync(action => action.TenantId == instance.TenantId &&
                action.WorkflowInstanceId == instance.Id && action.NodeId == nodeId, token)) return;

        runtime.WorkflowActions.Add(new BuilderWorkflowAction
        {
            TenantId = instance.TenantId,
            WorkflowInstanceId = instance.Id,
            NodeId = nodeId,
            NodeType = "email-outcome",
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                requesterId = requesterId.ToString("D"),
                workflowId = instance.WorkflowId.ToString("D"),
                outcome
            })
        });
    }

    private static void QueueApprovalDecisionEmail(TenantRuntimeDbContext runtime,
        BuilderWorkflowTask task, string outcome, int pendingApprovers)
    {
        if (outcome is not ("approved" or "rejected" or "returned") ||
            !Guid.TryParse(task.WorkflowInstance.CreatedByUserId, out var requesterId)) return;

        runtime.WorkflowActions.Add(new BuilderWorkflowAction
        {
            TenantId = task.TenantId,
            WorkflowInstanceId = task.WorkflowInstanceId,
            NodeId = $"__requester-approval-decision-email:{task.Id:D}",
            NodeType = "email-notification",
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                notificationKind = "approval-decision",
                requesterId = requesterId.ToString("D"),
                workflowId = task.WorkflowInstance.WorkflowId.ToString("D"),
                outcome,
                approvalStage = task.Name,
                pendingApprovers,
                comment = task.DecisionComment
            })
        });
    }

    private static void QueueApprovalWaitingEmails(TenantRuntimeDbContext runtime,
        BuilderWorkflowInstance instance, WorkflowGraphInterpreter graph,
        IReadOnlyCollection<BuilderWorkflowTask> tasks)
    {
        if (!Guid.TryParse(instance.CreatedByUserId, out var requesterId)) return;

        foreach (var approvalGroup in tasks
                     .Where(task => graph.IsApprovalNode(task.BranchKey ?? string.Empty))
                     .GroupBy(task => (NodeId: task.BranchKey!, JoinKey: task.JoinKey ?? string.Empty)))
        {
            var groupTasks = approvalGroup.ToArray();
            if (groupTasks.Length == 0) continue;
            var notificationKey = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{approvalGroup.Key.NodeId}:{approvalGroup.Key.JoinKey}"));
            var nodeId = $"__requester-approval-waiting-email:{Convert.ToHexString(notificationKey.AsSpan(0, 16)).ToLowerInvariant()}";
            runtime.WorkflowActions.Add(new BuilderWorkflowAction
            {
                TenantId = instance.TenantId,
                WorkflowInstanceId = instance.Id,
                NodeId = nodeId,
                NodeType = "email-notification",
                PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
                {
                    notificationKind = "approval-status",
                    requesterId = requesterId.ToString("D"),
                    workflowId = instance.WorkflowId.ToString("D"),
                    outcome = "waiting",
                    approvalStage = groupTasks[0].Name,
                    pendingApprovers = groupTasks.Length
                })
            });
        }
    }

    private static void AddPlannedActions(TenantRuntimeDbContext db, Guid tenantId, Guid workflowInstanceId,
        IEnumerable<WorkflowGraphInterpreter.PlannedAction> actions)
    {
        foreach (var action in actions)
            db.WorkflowActions.Add(new BuilderWorkflowAction
            {
                TenantId = tenantId,
                WorkflowInstanceId = workflowInstanceId,
                NodeId = action.NodeId,
                NodeType = action.NodeType,
                PayloadJson = action.PayloadJson,
                ExecutionContextJson = action.ExecutionContextJson,
                RetryAt = action.RetryAt
            });
    }

}
