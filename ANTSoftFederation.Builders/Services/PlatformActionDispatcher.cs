using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Enums;
using System.Text.Json;

namespace SorteFederation.Builders.Services;

public sealed class PlatformActionDispatcher(
    NotificationService notifications,
    TenantWorkflowRuntimeService workflows,
    ConnectorExecutionService connectors,
    AuditService audit,
    BuilderDbContext metadata,
    RuleRecordActionService ruleRecordActions,
    ILogger<PlatformActionDispatcher> logger)
{
    public async Task DispatchAsync(PlatformEvent value, CancellationToken token)
    {
        using var payload = JsonDocument.Parse(value.PayloadJson);
        var root = payload.RootElement;
        if (root.TryGetProperty("ruleId", out var ruleNode) && Guid.TryParse(ruleNode.ToString(), out var ruleId))
        {
            Guid? scopedApplicationId = root.TryGetProperty("applicationId", out var scopedApplicationNode) &&
                Guid.TryParse(scopedApplicationNode.ToString(), out var parsedApplicationId) ? parsedApplicationId : null;
            var ruleIsEnabled = await metadata.Rules.IgnoreQueryFilters().AsNoTracking().AnyAsync(rule =>
                rule.Id == ruleId && rule.TenantId == value.TenantId && rule.Enabled &&
                (scopedApplicationId == null || rule.ApplicationId == scopedApplicationId.Value) &&
                rule.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
            if (!ruleIsEnabled) return;
        }

        switch (value.Type.ToLowerInvariant())
        {
            case "event.publish":
            case "event.audit":
                await audit.Record(new SorteFederation.Builders.Contracts.CreateAuditEventRequest(
                    value.TenantId, value.Type, "platform-event", value.Id, value.PayloadJson),
                    new System.Security.Claims.ClaimsPrincipal(), null, token);
                break;
            case "notification.send":
            case "notification.create":
                var isRuleNotification = string.Equals(value.Type, "notification.send", StringComparison.OrdinalIgnoreCase) &&
                    root.TryGetProperty("ruleId", out _);
                Guid? recipientId = isRuleNotification ? ResolveRuleNotificationRecipient(root) : RequiredGuid(root, "recipientId");
                if (recipientId is null) break; // Missing/invalid dynamic User values are not retried as permanent failures.
                if (isRuleNotification && !await notifications.IsActiveTenantUser(value.TenantId, recipientId.Value.ToString("D"), token))
                    break; // A rule recipient disabled after enqueue is safely skipped, not retried forever.
                await notifications.CreateFromPlatformEvent(new SorteFederation.Builders.Contracts.CreateNotificationRequest(
                    value.TenantId,
                    recipientId.Value.ToString("D"),
                    Required(root, "title"),
                    Required(root, "message"),
                    Optional(root, "type"), Optional(root, "actionUrl")),
                    value.Id, Elevated(), token);
                break;
            case "notification.created":
                // NotificationService already persisted the notification. This event is an audit/transport hook.
                break;
            case "workflow.start":
                var workflowId = RequiredGuid(root, "workflowId");
                var workflowIsPublished = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking().AnyAsync(workflow =>
                    workflow.Id == workflowId && workflow.TenantId == value.TenantId &&
                    workflow.Status == DefinitionStatus.Published &&
                    workflow.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
                if (!workflowIsPublished) break;
                await workflows.StartScheduled(new SorteFederation.Builders.Contracts.StartWorkflowRequest(
                    value.TenantId, workflowId, RequiredGuid(root, "recordId")), token,
                    value.Id, Optional(root, "data"), Optional(root, "triggeredByUserId"), "rule-action");
                break;
            case "record.field.set":
                if (!root.TryGetProperty("value", out var valueNode) || valueNode.ValueKind is JsonValueKind.Null or JsonValueKind.Array or JsonValueKind.Object)
                    throw new InvalidOperationException("A record.field.set action requires a primitive value.");
                var actionApplicationId = RequiredGuid(root, "applicationId");
                await ruleRecordActions.ApplyAsync(value.TenantId, actionApplicationId,
                    RequiredGuid(root, "objectId"), RequiredGuid(root, "recordId"), Required(root, "field"),
                    valueNode, Optional(root, "triggeredByUserId"), token);
                break;
            case "workflow.trigger":
                var triggeredWorkflowId = RequiredGuid(root, "workflowId");
                var triggerWorkflowIsPublished = await metadata.Workflows.IgnoreQueryFilters().AsNoTracking().AnyAsync(workflow =>
                    workflow.Id == triggeredWorkflowId && workflow.TenantId == value.TenantId &&
                    workflow.Status == DefinitionStatus.Published &&
                    workflow.RecordState == SorteFederation.GlobalEnums.RecordState.Active, token);
                if (!triggerWorkflowIsPublished) break;
                await workflows.StartTriggeredAsync(value.TenantId, triggeredWorkflowId,
                    RequiredGuid(root, "objectId"), RequiredGuid(root, "recordId"), Required(root, "eventName"),
                    value.Id, Optional(root, "dataJson"), Optional(root, "actorUserId"), token);
                break;
            case "connector.execute":
                var connectorId = RequiredGuid(root, "connectorId");
                var connectorResult = await connectors.Execute(new SorteFederation.Builders.Contracts.ExecuteConnectorRequest(
                    value.TenantId, connectorId, Optional(root, "payloadJson")), token);
                if (connectorResult is Microsoft.AspNetCore.Http.HttpResults.StatusCodeHttpResult status && status.StatusCode >= 400)
                    throw new InvalidOperationException($"Connector action returned HTTP {status.StatusCode}.");
                break;
            default:
                if (value.Type.StartsWith("connector.", StringComparison.OrdinalIgnoreCase))
                    logger.LogWarning("Skipping platform action {ActionType} for event {EventId}: connector actions require the authenticated connector execution path.",
                        value.Type, value.Id);
                else
                    logger.LogWarning("Skipping unsupported platform action {ActionType} for event {EventId} in tenant {TenantId}.",
                        value.Type, value.Id, value.TenantId);
                break;
        }
    }

    private static string Required(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new InvalidOperationException($"Action payload requires '{name}'.");
    private static string? Optional(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static Guid RequiredGuid(JsonElement root, string name) => Guid.TryParse(Required(root, name), out var value) ? value : throw new InvalidOperationException($"Action payload requires a valid '{name}'.");
    private static Guid? ResolveRuleNotificationRecipient(JsonElement root)
    {
        if (root.TryGetProperty("recipientId", out var idNode) && Guid.TryParse(idNode.ToString(), out var staticId)) return staticId;
        var fieldKey = Optional(root, "recipientField");
        if (string.IsNullOrWhiteSpace(fieldKey) || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var property in data.EnumerateObject())
            if (string.Equals(property.Name, fieldKey, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(property.Value.ToString(), out var recipientId)) return recipientId;
        return null;
    }
    private static System.Security.Claims.ClaimsPrincipal Elevated() => new(new System.Security.Claims.ClaimsIdentity(
        [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)], "platform-action"));
}
