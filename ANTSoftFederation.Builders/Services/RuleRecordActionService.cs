using System.Security.Claims;
using System.Text.Json;
using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Services;

/// <summary>Applies the bounded record.field.set rule action through the normal write validation pipeline.</summary>
public sealed class RuleRecordActionService(
    BuilderDbContext metadata,
    TenantRuntimeContextFactory runtimeFactory,
    FormRuntimeService forms,
    RuleDefinitionService rules,
    PurchaseOrganizationService purchaseOrganization,
    AuditService audit)
{
    public async Task ApplyAsync(Guid tenantId, Guid applicationId, Guid objectId, Guid recordId,
        string fieldKey, JsonElement requestedValue, string? actorUserId, CancellationToken token)
    {
        var field = await (from candidate in metadata.Fields.IgnoreQueryFilters().AsNoTracking()
            join obj in metadata.Objects.IgnoreQueryFilters().AsNoTracking() on candidate.ObjectId equals obj.Id
            join app in metadata.Applications.IgnoreQueryFilters().AsNoTracking() on obj.ApplicationId equals app.Id
            where candidate.TenantId == tenantId && candidate.ObjectId == objectId && candidate.Key == fieldKey &&
                candidate.RecordState == RecordState.Active && obj.TenantId == tenantId &&
                obj.ApplicationId == applicationId && obj.RecordState == RecordState.Active &&
                app.TenantId == tenantId && app.Id == applicationId && app.RecordState == RecordState.Active
            select candidate).SingleOrDefaultAsync(token)
            ?? throw new InvalidOperationException("The rule action target field is not part of its application data object.");
        if (field.ReadOnly || FormRuntimeService.IsCalculated(field))
            throw new InvalidOperationException("A rule action cannot change a read-only or calculated field.");
        RulesRuntimeService.ValidateActionValue(field.Type, requestedValue, $"actions[{fieldKey}]");

        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, BuilderRoleNames.SystemAdmin),
             new Claim(ClaimTypes.NameIdentifier, actorUserId ?? "rule-action")], "rule-action"));
        await using var runtime = await runtimeFactory.CreateForWorkerAsync(tenantId, token);
        var strategy = runtime.Database.CreateExecutionStrategy();
        Guid? updatedRecordId = await strategy.ExecuteAsync<Guid?>(async () =>
        {
            runtime.ChangeTracker.Clear();
            await using var transaction = await runtime.Database.BeginTransactionAsync(token);
            var targetObjectId = await runtime.Records.AsNoTracking().Where(value => value.TenantId == tenantId &&
                value.ObjectId == objectId && value.Id == recordId).Select(value => (Guid?)value.ObjectId).SingleOrDefaultAsync(token)
                ?? throw new InvalidOperationException("The rule action source record no longer exists.");
            await TenantRecordWriteLock.AcquireAsync(runtime, tenantId, targetObjectId, token);
            var record = await runtime.Records.SingleOrDefaultAsync(value => value.TenantId == tenantId &&
                value.ObjectId == objectId && value.Id == recordId, token)
                ?? throw new InvalidOperationException("The rule action source record no longer exists.");

            using var originalDocument = JsonDocument.Parse(record.DataJson);
            var original = originalDocument.RootElement;
            if (original.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("The source record data is not a JSON object.");
            var current = original.EnumerateObject().FirstOrDefault(property =>
                string.Equals(property.Name, fieldKey, StringComparison.OrdinalIgnoreCase));
            if (current.Name is not null && JsonValuesEqual(current.Value, requestedValue))
            {
                await transaction.CommitAsync(token);
                return null;
            }

            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in original.EnumerateObject()) values[property.Name] = property.Value.Clone();
            foreach (var existingKey in values.Keys.Where(key => string.Equals(key, fieldKey, StringComparison.OrdinalIgnoreCase)).ToArray())
                values.Remove(existingKey);
            values[fieldKey] = requestedValue.Clone();
            var proposedJson = JsonSerializer.Serialize(values);
            var dataJson = await forms.PreserveUnwritableFieldsAsync(tenantId, objectId, record.DataJson, proposedJson, user, token);
            dataJson = await forms.PrepareForWrite(tenantId, objectId, dataJson, token);
            await purchaseOrganization.ValidateAsync(tenantId, objectId, dataJson, record.DataJson, record.Id, token);
            var validation = await forms.Validate(new ValidateFormRequest(tenantId, objectId, dataJson), user, token, record.DataJson);
            var ruleErrors = await rules.ValidateRecordWriteAsync(tenantId, objectId, "record.updated", dataJson, token, record.DataJson);
            var aggregateErrors = await rules.ValidateAggregateRecordWriteAsync(runtime, tenantId, objectId,
                "record.updated", dataJson, record.Id, token);
            if (!validation.Valid || ruleErrors.Count > 0 || aggregateErrors.Count > 0)
                throw new InvalidOperationException(string.Join(" ", validation.Errors.Concat(ruleErrors).Concat(aggregateErrors)));

            record.DataJson = dataJson;
            record.Version++;
            record.UpdatedAt = DateTimeOffset.UtcNow;
            runtime.WorkflowTriggerOutbox.AddRange(await rules.CreateWorkflowTriggerEventsAsync(tenantId, objectId,
                "record.updated", record.Id, record.Version, dataJson, actorUserId, token));
            // Rule-generated field writes deliberately do not enqueue another rule-trigger event,
            // preventing recursive rules from toggling values indefinitely.
            await runtime.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return record.Id;
        });
        if (updatedRecordId is null) return;
        await audit.Record(new CreateAuditEventRequest(tenantId, "record.updated", "record", updatedRecordId.Value,
            JsonSerializer.Serialize(new { source = "rule.field.set", field = fieldKey })), user, null, token);
    }

    private static bool JsonValuesEqual(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind)
            return left.ValueKind == JsonValueKind.Number && right.ValueKind == JsonValueKind.Number &&
                left.TryGetDecimal(out var firstNumber) && right.TryGetDecimal(out var secondNumber) && firstNumber == secondNumber;
        return left.ValueKind switch
        {
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => left.TryGetDecimal(out var firstNumber) && right.TryGetDecimal(out var secondNumber)
                ? firstNumber == secondNumber : left.GetRawText() == right.GetRawText(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => left.ValueKind == right.ValueKind,
            _ => left.GetRawText() == right.GetRawText()
        };
    }
}
