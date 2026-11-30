using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints.Workflow;

public sealed class WorkflowRuntimeEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapWorkflowRuntimeEndpoints(endpoints);

public static IEndpointRouteBuilder MapWorkflowRuntimeEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/workflow-instances", async (StartWorkflowRequest request, TenantWorkflowRuntimeService service, PurchaseApprovalRuntimeService approvals, CancellationToken token) =>
        {
            if (await approvals.IsApprovalWorkflow(request.TenantId, request.WorkflowId, token)) return Results.BadRequest("Submit purchase requests through the approval submission action.");
            try { return Results.Ok(await service.Start(request, token)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/workflow-tasks/{taskId:guid}/complete", async (Guid taskId, CompleteWorkflowTaskRequest request, TenantWorkflowRuntimeService service, PurchaseApprovalRuntimeService approvals, CancellationToken token) =>
        {
            if (await approvals.IsApprovalTask(request.TenantId, taskId, token)) return Results.BadRequest("Purchase approval tasks require an approve or reject decision.");
            try
            {
                return await service.Complete(request with { TaskId = taskId }, token) ? Results.NoContent() : Results.NotFound();
            }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { error = "Another request changed this workflow task. Refresh the workflow and retry if it is still active." });
            }
            catch (ArgumentException exception)
            {
                return Results.BadRequest(new { error = exception.Message });
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound();
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Forbid();
            }
            catch (InvalidOperationException exception)
            {
                return Results.Conflict(new { error = exception.Message });
            }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/workflow-instances/{instanceId:guid}/transition", (Guid instanceId, TransitionWorkflowRequest request, TenantWorkflowRuntimeService service, CancellationToken token) => service.Transition(request with { InstanceId = instanceId }, token)).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/workflow-instances", (Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) => service.List(tenantId, token)).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/workflow-instances/{instanceId:guid}/history", async (Guid instanceId, Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try { return Results.Ok(await service.History(tenantId, instanceId, token)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/workflow-instances/{instanceId:guid}/failed-actions", async (Guid instanceId, Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try { return Results.Ok(await service.FailedActions(tenantId, instanceId, token)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/workflow-instances/{instanceId:guid}/failed-actions/{actionId:guid}/retry", async (Guid instanceId, Guid actionId, Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try { return await service.RetryFailedAction(tenantId, instanceId, actionId, token) ? Results.Accepted() : Results.Conflict(); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/applications/{applicationId:guid}/workflow-trigger-events/failed", async (Guid applicationId, Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try { return Results.Ok(await service.FailedTriggerEvents(tenantId, applicationId, token)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/applications/{applicationId:guid}/workflow-actions/failed", async (Guid applicationId,
            Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try { return Results.Ok(await service.FailedApplicationActions(tenantId, applicationId, token)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/applications/{applicationId:guid}/workflow-actions/{instanceId:guid}/{actionId:guid}/retry",
            async (Guid applicationId, Guid instanceId, Guid actionId, Guid tenantId,
                TenantWorkflowRuntimeService service, CancellationToken token) =>
            {
                try { return await service.RetryFailedApplicationAction(tenantId, applicationId, instanceId, actionId, token)
                    ? Results.Accepted() : Results.Conflict(); }
                catch (KeyNotFoundException) { return Results.NotFound(); }
                catch (UnauthorizedAccessException) { return Results.Forbid(); }
            }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/applications/{applicationId:guid}/workflow-task-notifications/issues",
            (Func<Guid, Guid, ClaimsPrincipal, BuilderDbContext, TenantRuntimeContextFactory, CancellationToken, Task<IResult>>)(async (
            Guid applicationId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext metadata,
            TenantRuntimeContextFactory runtimeFactory, CancellationToken token) =>
        {
            var application = await metadata.Applications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(app =>
                app.Id == applicationId && app.TenantId == tenantId && app.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();

            var workflows = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
                .Where(workflow => workflow.TenantId == tenantId && workflow.ApplicationId == applicationId)
                .Select(workflow => new { workflow.Id, workflow.Name }).ToDictionaryAsync(item => item.Id, token);
            if (workflows.Count == 0) return Results.Ok(Array.Empty<object>());
            var workflowIds = workflows.Keys.ToArray();
            await using var runtime = await runtimeFactory.CreateAsync(tenantId, token);
            var issues = await runtime.WorkflowTasks.AsNoTracking().Where(task => task.TenantId == tenantId &&
                    !task.Completed && task.NotificationSentAt == null && task.NotificationLastError != null &&
                    workflowIds.Contains(task.WorkflowInstance.WorkflowId))
                .OrderByDescending(task => task.NotificationRetryAt ?? task.UpdatedAt)
                .Take(100)
                .Select(task => new
                {
                    id = task.Id,
                    workflowInstanceId = task.WorkflowInstanceId,
                    workflowId = task.WorkflowInstance.WorkflowId,
                    name = task.Name,
                    assignedTo = task.AssignedTo,
                    attempts = task.NotificationAttempts,
                    retryAt = task.NotificationRetryAt,
                    issueCode = task.NotificationLastError == "The assignee is not an active member of this application."
                        ? "assigneeMembership" : "deliveryRetrying",
                    updatedAt = task.UpdatedAt
                }).ToListAsync(token);
            return Results.Ok(issues.Where(issue => workflows.ContainsKey(issue.workflowId)).Select(issue => new
            {
                issue.id, issue.workflowInstanceId, issue.workflowId, workflowName = workflows[issue.workflowId].Name,
                issue.name, issue.assignedTo, issue.attempts, issue.retryAt, issue.issueCode, issue.updatedAt
            }));
        })).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/applications/{applicationId:guid}/workflow-task-notifications/{taskId:guid}/retry",
            (Func<Guid, Guid, Guid, ClaimsPrincipal, BuilderDbContext, TenantRuntimeContextFactory, CancellationToken, Task<IResult>>)(async (
            Guid applicationId, Guid taskId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext metadata,
            TenantRuntimeContextFactory runtimeFactory, CancellationToken token) =>
        {
            var application = await metadata.Applications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(app =>
                app.Id == applicationId && app.TenantId == tenantId && app.RecordState == RecordState.Active, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, application)) return Results.Forbid();
            var workflowIds = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
                .Where(workflow => workflow.TenantId == tenantId && workflow.ApplicationId == applicationId)
                .Select(workflow => workflow.Id).ToArrayAsync(token);
            if (workflowIds.Length == 0) return Results.NotFound();

            await using var runtime = await runtimeFactory.CreateAsync(tenantId, token);
            var now = DateTimeOffset.UtcNow;
            var updated = await runtime.WorkflowTasks.Where(task => task.Id == taskId && task.TenantId == tenantId &&
                    !task.Completed && task.NotificationSentAt == null && task.NotificationLastError != null &&
                    task.NotificationLeaseId == null && workflowIds.Contains(task.WorkflowInstance.WorkflowId))
                .ExecuteUpdateAsync(update => update
                    .SetProperty(task => task.NotificationRetryAt, now)
                    .SetProperty(task => task.NotificationAttempts, 0)
                    .SetProperty(task => task.NotificationLastError, (string?)null), token);
            if (updated == 0) return Results.Conflict(new { error = "The notification is already processing, resolved, or no longer belongs to this application." });

            metadata.AuditEvents.Add(new BuilderAuditEvent
            {
                TenantId = tenantId,
                EventType = "workflow.task-notification.retry-requested",
                ResourceType = "workflow-task",
                ResourceId = taskId,
                ActorId = ApplicationEditingPolicy.UserId(user),
                DataJson = JsonSerializer.Serialize(new { applicationId })
            });
            await metadata.SaveChangesAsync(token);
            return Results.Accepted();
        })).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/applications/{applicationId:guid}/workflow-trigger-events/{eventId:guid}/retry", async (Guid applicationId, Guid eventId, Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try { return await service.RetryFailedTriggerEvent(tenantId, applicationId, eventId, token) ? Results.Accepted() : Results.Conflict(); }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapGet("/workflow-tasks/inbox", (Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) => service.Inbox(tenantId, token)).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/workflow-instances/{instanceId:guid}/cancel", async (Guid instanceId, Guid tenantId, TenantWorkflowRuntimeService service, CancellationToken token) => await service.Cancel(tenantId, instanceId, token) ? Results.NoContent() : Results.NotFound()).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPut("/workflow-tasks/{taskId:guid}/assignment", async (Guid taskId, AssignWorkflowTaskRequest request, TenantWorkflowRuntimeService service, CancellationToken token) =>
        {
            try
            {
                return await service.Assign(request.TenantId, taskId, request.AssignedTo, token)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (UnauthorizedAccessException) { return Results.Forbid(); }
            catch (ArgumentException exception) { return Results.BadRequest(new { error = exception.Message }); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (InvalidOperationException exception) { return Results.Conflict(new { error = exception.Message }); }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { error = "Another request changed this workflow task. Refresh the workflow before reassigning it." });
            }
        }).RequireAuthorization().WithTags("Workflow Runtime");
        endpoints.MapPost("/purchase-approvals/submit", (SubmitPurchaseApprovalRequest request, PurchaseApprovalRuntimeService service, CancellationToken token) => service.Submit(request, token)).RequireAuthorization().WithTags("Purchase Approvals");
        endpoints.MapPost("/purchase-approvals/tasks/{taskId:guid}/decision", async (Guid taskId, PurchaseApprovalDecisionRequest request, PurchaseApprovalRuntimeService service, CancellationToken token) =>
        {
            try
            {
                return await service.Decide(request.TenantId, taskId, request, token) ? Results.NoContent() : Results.NotFound();
            }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { error = "Another request already changed this approval. Refresh the task before making another decision." });
            }
        }).RequireAuthorization().WithTags("Purchase Approvals");
        return endpoints;
    }
}
