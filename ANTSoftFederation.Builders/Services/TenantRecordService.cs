using SorteFederation.Builders.Data.Domain;
using System.Security.Cryptography;

namespace SorteFederation.Builders.Services;

public sealed class TenantRecordService(
    BuilderDbContext metadata,
    TenantRuntimeContextFactory factory,
    FormRuntimeService forms,
    BuilderAuthorizationService authorization,
    AuditService audit,
    IHttpContextAccessor accessor,
    RuleDefinitionService rules,
    PurchaseOrganizationService purchaseOrganization)
{
    public async Task<BuilderRecord> Create(CreateRecordRequest request, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new ClaimsPrincipal();
        var dataJson = await PrepareCreateData(request, user, token);
        await using var runtime = await factory.CreateAsync(request.TenantId, token);
        var record = new BuilderRecord { TenantId = request.TenantId, ObjectId = request.ObjectId, DataJson = dataJson };
        runtime.Records.Add(record);
        await AddRecordCreatedEventsAsync(runtime, record, user, token);
        await runtime.SaveChangesAsync(token);
        await audit.Record(new CreateAuditEventRequest(request.TenantId, "record.created", "record", record.Id, null), user,
            accessor.HttpContext?.TraceIdentifier, token);
        return record;
    }

    /// <summary>Creates a record from a previously authenticated integration webhook and stores its deduplication receipt in the same runtime transaction.</summary>
    public async Task<BuilderRecord> CreateFromWebhook(Guid tenantId, Guid objectId, Guid connectorId,
        string deliveryId, string dataJson, CancellationToken token)
    {
        if (deliveryId.Length is < 1 or > 200 || deliveryId.Any(char.IsControl))
            throw new ArgumentException("Webhook delivery id is invalid.");
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, BuilderRoleNames.SystemAdmin),
                new Claim(ClaimTypes.NameIdentifier, $"webhook:{connectorId:N}")], "signed-integration-webhook"));
        var bodyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataJson)));
        await using var runtime = await factory.CreateForWorkerAsync(tenantId, token);

        async Task<BuilderRecord> ExistingOrConflict()
        {
            var receipt = await runtime.WebhookReceipts.AsNoTracking().SingleOrDefaultAsync(x =>
                x.TenantId == tenantId && x.ConnectorId == connectorId && x.DeliveryId == deliveryId, token);
            if (receipt is null) throw new InvalidOperationException("Webhook delivery could not be recorded.");
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(receipt.BodySha256), Convert.FromHexString(bodyHash)))
                throw new InvalidOperationException("Webhook delivery id was already used with a different request body.");
            return await runtime.Records.AsNoTracking().SingleOrDefaultAsync(x =>
                x.TenantId == tenantId && x.Id == receipt.RecordId, token)
                ?? throw new InvalidOperationException("Webhook delivery was already accepted, but its record is no longer available.");
        }

        var prior = await runtime.WebhookReceipts.AsNoTracking().AnyAsync(x => x.TenantId == tenantId &&
            x.ConnectorId == connectorId && x.DeliveryId == deliveryId, token);
        if (prior) return await ExistingOrConflict();
        var request = new CreateRecordRequest(tenantId, objectId, dataJson);
        var preparedJson = await PrepareCreateData(request, user, token);

        var strategy = runtime.Database.CreateExecutionStrategy();
        BuilderRecord record;
        var alreadyDelivered = false;
        try
        {
            record = await strategy.ExecuteAsync(async () =>
            {
                runtime.ChangeTracker.Clear();
                alreadyDelivered = false;
                await using var transaction = await runtime.Database.BeginTransactionAsync(token);
                var receipt = await runtime.WebhookReceipts.SingleOrDefaultAsync(x => x.TenantId == tenantId &&
                    x.ConnectorId == connectorId && x.DeliveryId == deliveryId, token);
                if (receipt is not null)
                {
                    await transaction.CommitAsync(token);
                    alreadyDelivered = true;
                    if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(receipt.BodySha256), Convert.FromHexString(bodyHash)))
                        throw new InvalidOperationException("Webhook delivery id was already used with a different request body.");
                    return new BuilderRecord { Id = receipt.RecordId, TenantId = tenantId, ObjectId = objectId, DataJson = "{}" };
                }

                var created = new BuilderRecord { TenantId = tenantId, ObjectId = objectId, DataJson = preparedJson };
                runtime.Records.Add(created);
                await AddRecordCreatedEventsAsync(runtime, created, user, token);
                runtime.WebhookReceipts.Add(new BuilderWebhookReceipt
                {
                    TenantId = tenantId, ConnectorId = connectorId, DeliveryId = deliveryId,
                    BodySha256 = bodyHash, RecordId = created.Id
                });
                await runtime.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
                return created;
            });
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException
            { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            runtime.ChangeTracker.Clear();
            alreadyDelivered = true;
            record = new BuilderRecord { TenantId = tenantId, ObjectId = objectId, DataJson = "{}" };
        }

        if (alreadyDelivered) record = await ExistingOrConflict();

        if (!alreadyDelivered)
            await audit.Record(new CreateAuditEventRequest(tenantId, "record.created", "record", record.Id,
                System.Text.Json.JsonSerializer.Serialize(new { source = "integration-webhook", connectorId, deliveryId })), user,
                accessor.HttpContext?.TraceIdentifier, token);
        return record;
    }

    private async Task<string> PrepareCreateData(CreateRecordRequest request, ClaimsPrincipal user, CancellationToken token)
    {
        await authorization.EnsureObjectAccess(request.TenantId, request.ObjectId, "create", user, token);
        var objectKey = await metadata.Objects.AsNoTracking().Where(x => x.Id == request.ObjectId && x.TenantId == request.TenantId)
            .Select(x => x.Key).SingleOrDefaultAsync(token);
        var dataJson = await forms.PrepareForWrite(request.TenantId, request.ObjectId, request.DataJson, token);
        if (PurchaseApprovalRecordRules.IsRequestObject(objectKey)) dataJson = PurchaseApprovalRecordRules.ForceDraftStatus(dataJson, "status");
        await purchaseOrganization.ValidateAsync(request.TenantId, request.ObjectId, dataJson, null, null, token);
        var valid = await forms.Validate(new ValidateFormRequest(request.TenantId, request.ObjectId, dataJson), user, token);
        var ruleErrors = await rules.ValidateRecordWriteAsync(request.TenantId, request.ObjectId,
            "record.created", dataJson, token);
        if (!valid.Valid || ruleErrors.Count > 0)
            throw new ArgumentException(string.Join(" ", valid.Errors.Concat(ruleErrors)));
        return dataJson;
    }

    private async Task AddRecordCreatedEventsAsync(TenantRuntimeDbContext runtime, BuilderRecord record,
        ClaimsPrincipal user, CancellationToken token)
    {
        runtime.RuleTriggerOutbox.Add(rules.CreateRuleTriggerEvent(record.TenantId, record.ObjectId,
            "record.created", record.Id, record.Version, record.DataJson, ApplicationEditingPolicy.UserId(user)));
        var triggerEvents = await rules.CreateWorkflowTriggerEventsAsync(record.TenantId, record.ObjectId,
            "record.created", record.Id, record.Version, record.DataJson,
            ApplicationEditingPolicy.UserId(user), token);
        runtime.WorkflowTriggerOutbox.AddRange(triggerEvents);
    }

    public async Task<BuilderRecord?> Get(Guid tenantId, Guid id, CancellationToken token)
    {
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var record = await runtime.Records.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id, token);
        if (record is null) return null;
        var user = accessor.HttpContext?.User;
        await authorization.EnsureRecordAccess(tenantId, record.ObjectId, record.Id, "read", user ?? new ClaimsPrincipal(), token);
        record.DataJson = await forms.FilterReadableAsync(tenantId, record.ObjectId, record.DataJson, user, token);
        return record;
    }

    public async Task<List<BuilderRecord>> Query(Guid tenantId, Guid objectId, string? search, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new ClaimsPrincipal();
        await authorization.EnsureObjectAccess(tenantId, objectId, "read", user, token);
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var records = await runtime.Records.AsNoTracking().Where(x => x.TenantId == tenantId && x.ObjectId == objectId)
            .OrderByDescending(x => x.UpdatedAt).Take(1000).ToListAsync(token);
        records = await authorization.FilterRecords(tenantId, objectId, "read", records, user, token);
        foreach (var record in records)
            record.DataJson = await forms.FilterReadableAsync(tenantId, record.ObjectId, record.DataJson, user, token);
        if (!string.IsNullOrWhiteSpace(search)) records = records.Where(x => x.DataJson.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        return records;
    }

    public async Task<BuilderRecord> Update(Guid tenantId, Guid id, UpdateRecordRequest request, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new ClaimsPrincipal();
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var record = await runtime.Records.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id, token)
            ?? throw new KeyNotFoundException("Record was not found.");
        await authorization.EnsureRecordAccess(tenantId, record.ObjectId, record.Id, "update", user, token);
        if (record.Version != request.Version) throw new InvalidOperationException("The record was changed by another request.");
        var originalJson = record.DataJson;
        var objectKey = await metadata.Objects.AsNoTracking().Where(x => x.Id == record.ObjectId && x.TenantId == tenantId)
            .Select(x => x.Key).SingleOrDefaultAsync(token);
        var mergedJson = await forms.PreserveUnwritableFieldsAsync(tenantId, record.ObjectId, originalJson, request.DataJson, user, token);
        var dataJson = await forms.PrepareForWrite(tenantId, record.ObjectId, mergedJson, token);
        if (PurchaseApprovalRecordRules.IsRequestObject(objectKey)) PurchaseApprovalRecordRules.EnsureStatusUnchanged(originalJson, dataJson, "status");
        await purchaseOrganization.ValidateAsync(tenantId, record.ObjectId, dataJson, originalJson, record.Id, token);
        var valid = await forms.Validate(new ValidateFormRequest(tenantId, record.ObjectId, dataJson), user, token, originalJson);
        var ruleErrors = await rules.ValidateRecordWriteAsync(tenantId, record.ObjectId,
            "record.updated", dataJson, token, originalJson);
        if (!valid.Valid || ruleErrors.Count > 0)
            throw new ArgumentException(string.Join(" ", valid.Errors.Concat(ruleErrors)));
        record.DataJson = dataJson;
        record.Version++;
        record.UpdatedAt = DateTimeOffset.UtcNow;
        var triggerEvents = await rules.CreateWorkflowTriggerEventsAsync(tenantId, record.ObjectId,
            "record.updated", record.Id, record.Version, dataJson,
            ApplicationEditingPolicy.UserId(user), token);
        runtime.WorkflowTriggerOutbox.AddRange(triggerEvents);
        runtime.RuleTriggerOutbox.Add(rules.CreateRuleTriggerEvent(tenantId, record.ObjectId,
            "record.updated", record.Id, record.Version, dataJson, ApplicationEditingPolicy.UserId(user)));
        await runtime.SaveChangesAsync(token);
        await audit.Record(new CreateAuditEventRequest(tenantId, "record.updated", "record", record.Id, null), user,
            accessor.HttpContext?.TraceIdentifier, token);
        return record;
    }

    public async Task<bool> Delete(Guid tenantId, Guid id, CancellationToken token)
    {
        var user = accessor.HttpContext?.User ?? new ClaimsPrincipal();
        await using var runtime = await factory.CreateAsync(tenantId, token);
        var record = await runtime.Records.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == id, token);
        if (record is null) return false;
        await authorization.EnsureRecordAccess(tenantId, record.ObjectId, record.Id, "delete", user, token);
        // Persist the deletion event in the same database commit as the record
        // removal so rule triggers are not lost if the process exits afterwards.
        runtime.RuleTriggerOutbox.Add(rules.CreateRuleTriggerEvent(tenantId, record.ObjectId,
            "record.deleted", record.Id, record.Version, record.DataJson, ApplicationEditingPolicy.UserId(user)));
        runtime.Records.Remove(record);
        await runtime.SaveChangesAsync(token);
        await audit.Record(new CreateAuditEventRequest(tenantId, "record.deleted", "record", record.Id, null), user,
            accessor.HttpContext?.TraceIdentifier, token);
        return true;
    }
}
