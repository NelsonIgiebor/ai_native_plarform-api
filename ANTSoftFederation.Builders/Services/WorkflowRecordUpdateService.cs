using System.Security.Claims;
using System.Text.Json;
using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Services;

/// <summary>
/// Applies a workflow data-update node to the record that started the workflow.
/// Values are literal scalar constants; the normal form, relationship and rule
/// validation pipeline remains authoritative.
/// </summary>
public sealed class WorkflowRecordUpdateService(
    BuilderDbContext metadata,
    TenantRuntimeContextFactory runtimeFactory,
    FormRuntimeService forms,
    RuleDefinitionService rules,
    PurchaseOrganizationService purchaseOrganization,
    AuditService audit,
    ILogger<WorkflowRecordUpdateService> logger)
{
    public async Task ApplyAsync(Guid tenantId, Guid workflowInstanceId, JsonElement updates,
        CancellationToken token)
    {
        if (updates.ValueKind != JsonValueKind.Object || updates.EnumerateObject().Count() is < 1 or > 20)
            throw new InvalidOperationException("Workflow data update requires 1–20 scalar field values.");

        var requested = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in updates.EnumerateObject())
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(property.Name, @"\A[a-zA-Z][a-zA-Z0-9_-]{0,99}\z") ||
                property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) ||
                !requested.TryAdd(property.Name, property.Value.Clone()))
                throw new InvalidOperationException("Workflow data update contains a duplicate field or a non-scalar value.");
        }

        await using var runtime = await runtimeFactory.CreateForWorkerAsync(tenantId, token);
        var instanceInfo = await runtime.WorkflowInstances.AsNoTracking()
            .Where(instance => instance.Id == workflowInstanceId && instance.TenantId == tenantId)
            .Select(instance => new { instance.WorkflowId, instance.RecordId, instance.Status })
            .SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("Workflow instance for data update was not found.");
        if (instanceInfo.Status != WorkflowInstanceStatus.Running)
            throw new InvalidOperationException("Workflow is no longer running.");

        var recordInfo = await runtime.Records.AsNoTracking()
            .Where(record => record.Id == instanceInfo.RecordId && record.TenantId == tenantId)
            .Select(record => new { record.ObjectId })
            .SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The workflow source record no longer exists.");
        var applicationId = await metadata.Objects.IgnoreQueryFilters().AsNoTracking()
            .Where(obj => obj.Id == recordInfo.ObjectId && obj.TenantId == tenantId &&
                obj.RecordState == RecordState.Active)
            .Select(obj => (Guid?)obj.ApplicationId).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The workflow source data object is unavailable.");
        var workflowApplicationId = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking()
            .Where(workflow => workflow.Id == instanceInfo.WorkflowId && workflow.TenantId == tenantId)
            .Select(workflow => (Guid?)workflow.ApplicationId).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The workflow definition is unavailable.");
        if (workflowApplicationId != applicationId)
            throw new InvalidOperationException("The workflow source record does not belong to the workflow application.");

        var fields = await metadata.Fields.IgnoreQueryFilters().AsNoTracking()
            .Where(field => field.TenantId == tenantId && field.ObjectId == recordInfo.ObjectId &&
                field.RecordState == RecordState.Active && requested.Keys.Contains(field.Key))
            .ToListAsync(token);
        if (fields.Count != requested.Count)
            throw new InvalidOperationException("Every workflow update field must belong to the source data object.");
        foreach (var field in fields)
        {
            if (field.ReadOnly || FormRuntimeService.IsCalculated(field))
                throw new InvalidOperationException($"Workflow cannot update read-only or calculated field '{field.Key}'.");
            RulesRuntimeService.ValidateActionValue(field.Type, requested[field.Key], $"updates[{field.Key}]");
        }

        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, BuilderRoleNames.SystemAdmin),
             new Claim(ClaimTypes.NameIdentifier, $"workflow:{instanceInfo.WorkflowId:D}")], "workflow-data-update"));
        var strategy = runtime.Database.CreateExecutionStrategy();
        var changed = await strategy.ExecuteAsync(async () =>
        {
            runtime.ChangeTracker.Clear();
            await using var transaction = await runtime.Database.BeginTransactionAsync(token);
            var instance = await runtime.WorkflowInstances.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."WorkflowInstances"
                WHERE "Id" = {workflowInstanceId} AND "TenantId" = {tenantId}
                FOR UPDATE
                """).SingleOrDefaultAsync(token);
            if (instance is null || instance.Status != WorkflowInstanceStatus.Running)
                throw new InvalidOperationException("Workflow is no longer running.");

            await TenantRecordWriteLock.AcquireAsync(runtime, tenantId, recordInfo.ObjectId, token);
            var record = await runtime.Records.SingleOrDefaultAsync(value =>
                value.Id == instance.RecordId && value.TenantId == tenantId &&
                value.ObjectId == recordInfo.ObjectId, token)
                ?? throw new InvalidOperationException("The workflow source record no longer exists.");
            using var originalDocument = JsonDocument.Parse(record.DataJson);
            if (originalDocument.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("The workflow source record data is not a JSON object.");

            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in originalDocument.RootElement.EnumerateObject())
                values[property.Name] = property.Value.Clone();
            foreach (var field in fields)
            {
                foreach (var oldKey in values.Keys.Where(key =>
                    string.Equals(key, field.Key, StringComparison.OrdinalIgnoreCase)).ToArray())
                    values.Remove(oldKey);
                values[field.Key] = requested[field.Key].Clone();
            }
            var proposedJson = JsonSerializer.Serialize(values);
            var dataJson = await forms.PreserveUnwritableFieldsAsync(tenantId, recordInfo.ObjectId,
                record.DataJson, proposedJson, user, token);
            dataJson = await forms.PrepareForWrite(tenantId, recordInfo.ObjectId, dataJson, token);
            await purchaseOrganization.ValidateAsync(tenantId, recordInfo.ObjectId, dataJson,
                record.DataJson, record.Id, token);
            var validation = await forms.Validate(new ValidateFormRequest(tenantId, recordInfo.ObjectId,
                dataJson), user, token, record.DataJson);
            var ruleErrors = await rules.ValidateRecordWriteAsync(tenantId, recordInfo.ObjectId,
                "record.updated", dataJson, token, record.DataJson);
            var aggregateErrors = await rules.ValidateAggregateRecordWriteAsync(runtime, tenantId,
                recordInfo.ObjectId, "record.updated", dataJson, record.Id, token);
            if (!validation.Valid || ruleErrors.Count > 0 || aggregateErrors.Count > 0)
                throw new InvalidOperationException(string.Join(" ",
                    validation.Errors.Concat(ruleErrors).Concat(aggregateErrors)));

            if (string.Equals(record.DataJson, dataJson, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(token);
                return false;
            }

            record.DataJson = dataJson;
            record.Version++;
            record.UpdatedAt = DateTimeOffset.UtcNow;
            record.UpdatedByUserId = $"workflow:{instance.WorkflowId:D}";
            runtime.RuleTriggerOutbox.Add(rules.CreateRuleTriggerEvent(tenantId, record.ObjectId,
                "record.updated", record.Id, record.Version, dataJson, record.UpdatedByUserId));
            runtime.WorkflowTriggerOutbox.AddRange(await rules.CreateWorkflowTriggerEventsAsync(tenantId,
                record.ObjectId, "record.updated", record.Id, record.Version, dataJson,
                record.UpdatedByUserId, token, excludedWorkflowId: instance.WorkflowId));
            await runtime.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return true;
        });

        if (!changed) return;

        try
        {
            await audit.Record(new CreateAuditEventRequest(tenantId, "record.updated", "record",
                instanceInfo.RecordId, JsonSerializer.Serialize(new
                {
                    source = "workflow.data-update",
                    workflowId = instanceInfo.WorkflowId,
                    fields = requested.Keys.Order(StringComparer.Ordinal).ToArray()
                })), user, $"workflow-data-update:{workflowInstanceId:D}", token);
        }
        catch (Exception exception)
        {
            // The tenant record and trigger outboxes have already committed. Do not
            // make the action retry and report failure after that durable write;
            // include the workflow instance ID so the missed audit can be found.
            logger.LogError(exception,
                "Workflow record update committed but its audit event could not be saved for instance {WorkflowInstanceId} in tenant {TenantId}.",
                workflowInstanceId, tenantId);
        }
    }
}
