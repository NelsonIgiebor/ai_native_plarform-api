 
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Globalization; 

namespace UppaFederation.Builders.Services;

/// <summary>
/// Provides rule definition management, validation, evaluation, and trigger processing for tenant applications.
/// </summary>
/// <param name="db">The database context for builder data and rule definitions.</param>
/// <param name="runtime">The service that evaluates rule definitions.</param>
/// <param name="audit">The service that records rule-related audit events.</param>
/// <param name="accessor">The accessor for the current HTTP context.</param>
/// <param name="queue">The queue for platform events.</param>
/// <param name="logger">The logger for rule processing and validation.</param>
public sealed class RuleDefinitionService(BuilderDbContext db, RulesRuntimeService runtime, AuditService audit,
    IHttpContextAccessor accessor, PlatformEventQueue queue, ILogger<RuleDefinitionService> logger)
{
    /// <summary>
    /// Creates a rule-trigger outbox event with an identifier derived from its tenant, object, record, event name, and
    /// version.
    /// </summary>
    /// <remarks>Events with the same tenant, object, record, event name, and record version receive the same
    /// identifier.</remarks>
    /// <param name="tenantId">The identifier of the tenant associated with the event.</param>
    /// <param name="objectId">The identifier of the object associated with the event.</param>
    /// <param name="eventName">The name of the event.</param>
    /// <param name="recordId">The identifier of the record that triggered the event.</param>
    /// <param name="recordVersion">The version of the triggering record.</param>
    /// <param name="dataJson">The event data in JSON format.</param>
    /// <param name="actorUserId">The identifier of the user who triggered the event, or null if unavailable.</param>
    /// <returns>A rule-trigger outbox event populated with the supplied values.</returns>
    public BuilderRuleTriggerOutbox CreateRuleTriggerEvent(Guid tenantId, Guid objectId, string eventName,
        Guid recordId, int recordVersion, string dataJson, string? actorUserId)
    {
        var identity = $"rule-trigger:{tenantId:N}:{objectId:N}:{recordId:N}:{eventName}:{recordVersion}";
        var id = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
        return new BuilderRuleTriggerOutbox
        {
            Id = id,
            TenantId = tenantId,
            ObjectId = objectId,
            RecordId = recordId,
            EventName = eventName,
            RecordVersion = recordVersion,
            DataJson = dataJson,
            ActorUserId = actorUserId
        };
    }

    /// <summary>
    /// Processes an outbox trigger by evaluating matching rules and queueing their actions.
    /// </summary>
    /// <param name="trigger">The trigger outbox event to process.</param>
    /// <param name="token">The cancellation token for the operation.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async Task ProcessTriggerOutboxAsync(BuilderRuleTriggerOutbox trigger, CancellationToken token)
    {
        var rules = await db.Rules.AsNoTracking()
            .Where(x => x.TenantId == trigger.TenantId && x.Enabled && db.Objects.Any(o => o.Id == trigger.ObjectId && o.TenantId == trigger.TenantId && o.ApplicationId == x.ApplicationId))
            .ToListAsync(token);
        var user = new System.Security.Claims.ClaimsPrincipal();
        foreach (var rule in rules)
        {
            try
            {
                RulesRuntimeService.ValidateDefinition(rule.DefinitionJson);
                await ValidateActionReferencesAsync(db, trigger.TenantId, rule.ApplicationId, rule.DefinitionJson, token);
            }
            catch (Exception exception) when (exception is ArgumentException or JsonException)
            {
                logger.LogError(exception, "Skipping invalid legacy rule {RuleId} for tenant {TenantId}.", rule.Id, trigger.TenantId);
                db.PlatformEvents.Add(new BuilderPlatformEvent
                {
                    TenantId = trigger.TenantId,
                    Type = "rule.invalid",
                    Status = PlatformEventStatus.Failed,
                    Error = exception.Message.Length <= 4000 ? exception.Message : exception.Message[..4000],
                    PayloadJson = JsonSerializer.Serialize(new { ruleId = rule.Id, objectId = trigger.ObjectId })
                });
                await db.SaveChangesAsync(token);
                continue;
            }
            using var definition = JsonDocument.Parse(rule.DefinitionJson);
            // Aggregate caps are enforced synchronously inside the record-write transaction;
            // they have no post-commit actions and do not need an outbox execution.
            if (definition.RootElement.TryGetProperty("aggregateValidations", out _)) continue;
            if (definition.RootElement.TryGetProperty("objectId", out var boundObjectId) &&
                (!Guid.TryParse(boundObjectId.GetString(), out var expectedObjectId) || expectedObjectId != trigger.ObjectId)) continue;
            if (!definition.RootElement.TryGetProperty("trigger", out var triggerDefinition) ||
                !string.Equals(triggerDefinition.GetString(), trigger.EventName, StringComparison.OrdinalIgnoreCase)) continue;
            var result = await runtime.EvaluateAsync(new EvaluateRulesRequest(trigger.TenantId, rule.DefinitionJson, trigger.DataJson), user, token);
            if (!result.Matched || result.Actions is null) continue;
            await QueueActionsAsync(rule.Id, rule.ApplicationId, trigger.TenantId, trigger.ObjectId, trigger.RecordId, trigger.DataJson,
                rule.DefinitionJson, trigger.ActorUserId, token, trigger.Id);
            await RecordAudit(trigger.TenantId, "rule.triggered", rule.Id, token);
        }
    }

    /// <summary>
    /// Validates record data against enabled validation rules bound to the specified object.
    /// </summary>
    /// <param name="tenantId">The tenant that owns the object and its validation rules.</param>
    /// <param name="objectId">The object whose record data is being validated.</param>
    /// <param name="eventName">The event associated with the record write.</param>
    /// <param name="dataJson">The JSON data to validate.</param>
    /// <param name="token">A token to cancel the asynchronous operation.</param>
    /// <param name="previousDataJson">The previous record data as JSON, if available.</param>
    /// <returns>A list of validation error messages; the list is empty when no validation errors are found or the object does
    /// not exist in the tenant.</returns>
    /// <exception cref="InvalidOperationException">An enabled validation rule bound to the object is invalid.</exception>
    public async Task<IReadOnlyList<string>> ValidateRecordWriteAsync(Guid tenantId, Guid objectId,
        string eventName, string dataJson, CancellationToken token, string? previousDataJson = null)
    {
        var applicationId = await db.Objects.AsNoTracking()
            .Where(item => item.Id == objectId && item.TenantId == tenantId)
            .Select(item => (Guid?)item.ApplicationId)
            .SingleOrDefaultAsync(token);
        if (applicationId is null) return [];

        var rules = await db.Rules.AsNoTracking()
            .Where(rule => rule.TenantId == tenantId && rule.ApplicationId == applicationId && rule.Enabled)
            .Select(rule => new { rule.Id, rule.Name, rule.DefinitionJson })
            .ToListAsync(token);
        var errors = new List<string>();
        foreach (var rule in rules)
        {
            using var definition = JsonDocument.Parse(rule.DefinitionJson);
            var root = definition.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                (!root.TryGetProperty("validations", out _) && !root.TryGetProperty("transitions", out _)) ||
                !root.TryGetProperty("objectId", out var boundObjectId) ||
                boundObjectId.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(boundObjectId.GetString(), out var selectedObjectId) || selectedObjectId != objectId)
                continue;

            try
            {
                errors.AddRange(RulesRuntimeService.EvaluateValidationErrors(rule.DefinitionJson, dataJson, eventName, previousDataJson));
            }
            catch (Exception exception) when (exception is ArgumentException or JsonException or InvalidOperationException)
            {
                logger.LogError(exception, "Enabled record validation rule {RuleId} is invalid for tenant {TenantId}.", rule.Id, tenantId);
                throw new InvalidOperationException(
                    $"Enabled validation rule '{rule.Name}' is invalid. Correct or disable it before changing records.", exception);
            }
        }
        return errors;
    }

    /// <summary>
    /// Validates aggregate rules for a proposed record write.
    /// </summary>
    /// <param name="runtimeContext">The tenant runtime database context with an active record-write transaction.</param>
    /// <param name="tenantId">The ID of the tenant that owns the record.</param>
    /// <param name="objectId">The ID of the object being written.</param>
    /// <param name="eventName">The event name used to select applicable aggregate validations.</param>
    /// <param name="dataJson">The proposed record data in JSON format.</param>
    /// <param name="currentRecordId">The ID of the record being updated, or null when creating a record.</param>
    /// <param name="token">A token to monitor cancellation requests.</param>
    /// <returns>A read-only list of validation error messages; an empty list indicates that the proposed write passes aggregate
    /// validation.</returns>
    /// <exception cref="InvalidOperationException">The runtime context has no active transaction, or an enabled aggregate validation rule is invalid.</exception>
    public async Task<IReadOnlyList<string>> ValidateAggregateRecordWriteAsync(TenantRuntimeDbContext runtimeContext,
        Guid tenantId, Guid objectId, string eventName, string dataJson, Guid? currentRecordId, CancellationToken token)
    {
        if (runtimeContext.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Aggregate rule evaluation requires an active record-write transaction.");

        var fieldTypes = await db.Fields.AsNoTracking().Where(field =>
                field.TenantId == tenantId && field.ObjectId == objectId)
            .ToDictionaryAsync(field => field.Key, field => field.Type, StringComparer.Ordinal, token);
        var rules = await db.Rules.AsNoTracking()
            .Where(rule => rule.TenantId == tenantId && rule.Enabled &&
                db.Objects.Any(item => item.Id == objectId && item.TenantId == tenantId && item.ApplicationId == rule.ApplicationId))
            .Select(rule => new { rule.Id, rule.Name, rule.DefinitionJson })
            .ToListAsync(token);
        var errors = new List<string>();
        foreach (var rule in rules)
        {
            JsonDocument definition;
            try { definition = JsonDocument.Parse(rule.DefinitionJson); }
            catch (JsonException exception)
            {
                logger.LogError(exception, "Skipping malformed rule definition {RuleId} while checking aggregates for object {ObjectId}.", rule.Id, objectId);
                continue;
            }
            using (definition)
            {
                var root = definition.RootElement;
                if (!root.TryGetProperty("aggregateValidations", out _) ||
                    !root.TryGetProperty("objectId", out var boundObjectId) ||
                    boundObjectId.ValueKind != JsonValueKind.String ||
                    !Guid.TryParse(boundObjectId.GetString(), out var selectedObjectId) || selectedObjectId != objectId)
                    continue;
            }
            try
            {
                RulesRuntimeService.ValidateDefinition(rule.DefinitionJson);
                RulesRuntimeService.ValidateFieldCompatibility(rule.DefinitionJson, fieldTypes);
                foreach (var check in RulesRuntimeService.GetAggregateRuleChecks(rule.DefinitionJson, dataJson, eventName))
                {
                    if (check.InvalidProposedValue || check.MissingGroupValue)
                    {
                        errors.Add(check.Message);
                        continue;
                    }
                    var priorTotal = await ReadAggregateTotalAsync(runtimeContext, tenantId, objectId,
                        currentRecordId, check, token);
                    if (priorTotal + check.ProposedValue > check.Maximum) errors.Add(check.Message);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or JsonException or InvalidOperationException or OverflowException)
            {
                logger.LogError(exception, "Enabled aggregate validation rule {RuleId} is invalid for tenant {TenantId}.", rule.Id, tenantId);
                throw new InvalidOperationException(
                    $"Enabled aggregate validation rule '{rule.Name}' is invalid. Correct or disable it before changing records.", exception);
            }
        }
        return errors;
    }

    /// <summary>
    /// Reads the aggregate total for records matching the specified tenant, object, and grouping criteria.
    /// </summary>
    /// <param name="runtimeContext">The tenant runtime database context.</param>
    /// <param name="tenantId">The identifier of the tenant whose records are included.</param>
    /// <param name="objectId">The identifier of the object whose records are included.</param>
    /// <param name="excludedRecordId">The optional record identifier to exclude from the total.</param>
    /// <param name="check">The aggregate rule check specifying the field to sum and grouping criteria.</param>
    /// <param name="token">A cancellation token for the database operation.</param>
    /// <returns>The sum of numeric values in the specified field, or zero when no matching numeric values exist.</returns>
    private static async Task<decimal> ReadAggregateTotalAsync(TenantRuntimeDbContext runtimeContext,
        Guid tenantId, Guid objectId, Guid? excludedRecordId, RulesRuntimeService.AggregateRuleCheck check,
        CancellationToken token)
    {
        var command = runtimeContext.Database.GetDbConnection().CreateCommand();
        await using (command)
        {
            command.Transaction = runtimeContext.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = """
                SELECT COALESCE(SUM(CASE
                    WHEN jsonb_typeof("DataJson" -> @sum_field) = 'number'
                    THEN ("DataJson" ->> @sum_field)::numeric
                    ELSE 0
                END), 0)
                FROM builders_runtime."Records"
                WHERE "TenantId" = @tenant_id
                  AND "ObjectId" = @object_id
                  AND "DataJson" @> CAST(@group_values AS jsonb)
                  AND (@excluded_record_id IS NULL OR "Id" <> @excluded_record_id);
                """;
            AddParameter(command, "sum_field", check.FieldKey, DbType.String);
            AddParameter(command, "tenant_id", tenantId, DbType.Guid);
            AddParameter(command, "object_id", objectId, DbType.Guid);
            AddParameter(command, "group_values", JsonSerializer.Serialize(check.GroupValues), DbType.String);
            AddParameter(command, "excluded_record_id", excludedRecordId is null ? DBNull.Value : excludedRecordId.Value, DbType.Guid);
            var result = await command.ExecuteScalarAsync(token);
            return Convert.ToDecimal(result, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Creates a parameter with the specified name, value, and database type, then adds it to the command.
    /// </summary>
    /// <param name="command">The command to add the parameter to.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The value to assign to the parameter.</param>
    /// <param name="type">The database type to assign to the parameter.</param>
    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value, DbType type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    /// <summary>
    /// Creates outbox events for published workflows that match a record event.
    /// </summary>
    /// <remarks>Workflows with invalid trigger definitions are logged and skipped.</remarks>
    /// <param name="tenantId">The tenant that owns the object and workflows.</param>
    /// <param name="objectId">The object associated with the record event.</param>
    /// <param name="eventName">The record event name; only "record.created" and "record.updated" are processed.</param>
    /// <param name="recordId">The ID of the affected record.</param>
    /// <param name="recordVersion">The version of the affected record.</param>
    /// <param name="dataJson">The record event data in JSON format.</param>
    /// <param name="actorUserId">The ID of the user who caused the event, if available.</param>
    /// <param name="token">A cancellation token for the asynchronous database queries.</param>
    /// <param name="excludedWorkflowId">The ID of a workflow to exclude, if specified.</param>
    /// <returns>The outbox events for matching published workflows, or an empty list if none match.</returns>
    public async Task<IReadOnlyList<BuilderWorkflowTriggerOutbox>> CreateWorkflowTriggerEventsAsync(
        Guid tenantId, Guid objectId, string eventName, Guid recordId, int recordVersion, string dataJson,
        string? actorUserId, CancellationToken token, Guid? excludedWorkflowId = null)
    {
        if (eventName is not ("record.created" or "record.updated")) return [];
        var applicationId = await db.Objects.AsNoTracking().Where(x => x.Id == objectId && x.TenantId == tenantId)
            .Select(x => (Guid?)x.ApplicationId).SingleOrDefaultAsync(token);
        if (applicationId is null) return [];
        var workflows = await db.Workflows.AsNoTracking().Where(x => x.TenantId == tenantId &&
            x.ApplicationId == applicationId && x.Status == DefinitionStatus.Published).ToListAsync(token);
        var events = new List<BuilderWorkflowTriggerOutbox>();
        foreach (var workflow in workflows)
        {
            if (workflow.Id == excludedWorkflowId) continue;
            try
            {
                if (!WorkflowGraphInterpreter.MatchesRecordEvent(workflow.DefinitionJson, eventName, objectId)) continue;
            }
            catch (Exception exception) when (exception is ArgumentException or JsonException)
            {
                logger.LogError(exception, "Skipping invalid workflow trigger {WorkflowId} for tenant {TenantId}.", workflow.Id, tenantId);
                continue;
            }

            var identity = $"workflow-trigger:{tenantId:N}:{workflow.Id:N}:{recordId:N}:{eventName}:{recordVersion}";
            var eventId = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
            events.Add(new BuilderWorkflowTriggerOutbox
            {
                Id = eventId,
                TenantId = tenantId,
                WorkflowId = workflow.Id,
                ObjectId = objectId,
                RecordId = recordId,
                EventName = eventName,
                RecordVersion = recordVersion,
                DataJson = dataJson,
                  WorkflowDefinitionJson = workflow.DefinitionJson,
                ActorUserId = actorUserId
            });
        }
        return events;
    }
    /// <summary>
    /// Creates a rule for an application.
    /// </summary>
    /// <param name="request">The rule details, including the tenant and application identifiers.</param>
    /// <param name="user">The user creating the rule.</param>
    /// <param name="token">The cancellation token for the asynchronous operation.</param>
    /// <returns>The created rule.</returns>
    /// <exception cref="KeyNotFoundException">The application was not found for the specified tenant.</exception>
    /// <exception cref="ArgumentException">The rule key, name, or definition is missing or exceeds supported size limits, or the definition is invalid.</exception>
    /// <exception cref="InvalidOperationException">A rule with the same key already exists in the application.</exception>
    public async Task<BuilderRule> CreateAsync(CreateRuleRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var application = await db.Applications.SingleOrDefaultAsync(x =>
            x.Id == request.ApplicationId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        EnsureCanManageRules(user, application);
        if (string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.DefinitionJson))
            throw new ArgumentException("Key, name, and definition are required.");
        if (request.Key.Trim().Length > 160 || request.Name.Trim().Length > 300 || request.DefinitionJson.Length > 1_000_000)
            throw new ArgumentException("Rule metadata exceeds the supported size limits.");
        if (await db.Rules.AnyAsync(x => x.TenantId == request.TenantId && x.ApplicationId == request.ApplicationId && x.Key == request.Key.Trim(), token))
            throw new InvalidOperationException("A rule with this key already exists in the application.");
        RulesRuntimeService.ValidateDefinition(request.DefinitionJson);
        await ValidateObjectFieldReferencesAsync(db, application, request.DefinitionJson, token);
        await ValidateActionReferencesAsync(db, request.TenantId, request.ApplicationId, request.DefinitionJson, token);
        var actorId = ApplicationEditingPolicy.UserId(user);
        var rule = new BuilderRule { TenantId = request.TenantId, ApplicationId = request.ApplicationId,
            Key = request.Key.Trim(), Name = request.Name.Trim(), DefinitionJson = request.DefinitionJson,
            Enabled = request.Enabled, CreatedByUserId = actorId };
        db.Rules.Add(rule);
        db.RuleVersions.Add(CreateVersion(rule, rule.Version, "created", actorId));
        await db.SaveChangesAsync(token);
        await RecordAudit(request.TenantId, "rule.created", rule.Id, token);
        return rule;
    }

    /// <summary>
    /// Lists the rules associated with an application in a tenant.
    /// </summary>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="applicationId">The application identifier.</param>
    /// <param name="user">The principal requesting the rules.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the matching rules ordered by name.</returns>
    /// <exception cref="KeyNotFoundException">The application was not found for the specified tenant.</exception>
    /// <exception cref="UnauthorizedAccessException">The principal cannot view rules for the application.</exception>
    public async Task<List<BuilderRule>> ListAsync(Guid tenantId, Guid applicationId,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == applicationId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        if (!ApplicationEditingPolicy.CanView(user, application) &&
            !(user.IsInRole(BuilderRoleNames.Developer) && BuilderApplicationCreationPolicy.CanGenerateForTenant(user, tenantId, out _)))
            throw new UnauthorizedAccessException("You cannot view rules for this application.");
        return await db.Rules.AsNoTracking().Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId)
            .OrderBy(x => x.Name).ToListAsync(token);
    }

    /// <summary>
    /// Updates an existing builder rule and records the updated rule version.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the rule.</param>
    /// <param name="ruleId">The identifier of the rule to update.</param>
    /// <param name="request">The values to apply to the rule.</param>
    /// <param name="user">The principal requesting the update.</param>
    /// <param name="token">The cancellation token for the operation.</param>
    /// <returns>The updated builder rule.</returns>
    /// <exception cref="KeyNotFoundException">The rule or tenant and rule association was not found.</exception>
    /// <exception cref="InvalidOperationException">The rule changed after it was loaded or a rule with the requested key already exists in the application.</exception>
    /// <exception cref="ArgumentException">The required rule values are missing or the rule metadata exceeds supported size limits.</exception>
    public async Task<BuilderRule> UpdateAsync(Guid tenantId, Guid ruleId, UpdateRuleRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var rule = await db.Rules.SingleOrDefaultAsync(x => x.Id == ruleId && x.TenantId == tenantId, token) ?? throw new KeyNotFoundException("Rule was not found.");
        await EnsureCanManageRulesAsync(user, tenantId, rule.ApplicationId, token);
        if (request.ExpectedVersion > 0 && rule.Version != request.ExpectedVersion)
            throw new InvalidOperationException("The rule was changed by another user. Reload it before saving.");
        if (string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.DefinitionJson)) throw new ArgumentException("Key, name, and definition are required.");
        if (request.Key.Trim().Length > 160 || request.Name.Trim().Length > 300 || request.DefinitionJson.Length > 1_000_000) throw new ArgumentException("Rule metadata exceeds the supported size limits.");
        RulesRuntimeService.ValidateDefinition(request.DefinitionJson);
        var application = await db.Applications.AsNoTracking().SingleAsync(x =>
            x.Id == rule.ApplicationId && x.TenantId == tenantId, token);
        await ValidateObjectFieldReferencesAsync(db, application, request.DefinitionJson, token);
        await ValidateActionReferencesAsync(db, tenantId, rule.ApplicationId, request.DefinitionJson, token);
        var newKey = request.Key.Trim();
        if (await db.Rules.AnyAsync(x => x.TenantId == tenantId && x.ApplicationId == rule.ApplicationId && x.Id != ruleId && x.Key == newKey, token))
            throw new InvalidOperationException("A rule with this key already exists in the application.");
        var actorId = ApplicationEditingPolicy.UserId(user);
        if (!await db.RuleVersions.AnyAsync(x => x.TenantId == tenantId && x.RuleId == ruleId && x.Revision == rule.Version, token))
            db.RuleVersions.Add(CreateVersion(rule, rule.Version, "baseline", actorId));
        rule.Key = newKey; rule.Name = request.Name.Trim(); rule.DefinitionJson = request.DefinitionJson;
        rule.Enabled = request.Enabled; rule.Version++; rule.UpdatedAt = DateTimeOffset.UtcNow; rule.UpdatedByUserId = actorId;
        db.RuleVersions.Add(CreateVersion(rule, rule.Version, "updated", actorId));
        await db.SaveChangesAsync(token); await RecordAudit(tenantId, "rule.updated", rule.Id, token); return rule;
    }

    /// <summary>
    /// Lists the recent versions of a rule for a tenant.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the rule.</param>
    /// <param name="ruleId">The identifier of the rule.</param>
    /// <param name="user">The principal requesting the rule history.</param>
    /// <param name="token">The token used to cancel the operation.</param>
    /// <returns>The rule versions, ordered from newest to oldest, limited to 100 entries.</returns>
    /// <exception cref="KeyNotFoundException">The rule or application was not found for the tenant.</exception>
    /// <exception cref="UnauthorizedAccessException">The principal is not authorized to view the application's rule history.</exception>
    public async Task<IReadOnlyList<RuleVersionSummary>> ListVersionsAsync(Guid tenantId, Guid ruleId,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var applicationId = await db.Rules.AsNoTracking().Where(x => x.Id == ruleId && x.TenantId == tenantId)
            .Select(x => (Guid?)x.ApplicationId).SingleOrDefaultAsync(token)
            ?? await db.RuleVersions.AsNoTracking().Where(x => x.RuleId == ruleId && x.TenantId == tenantId)
                .Select(x => (Guid?)x.ApplicationId).FirstOrDefaultAsync(token)
            ?? throw new KeyNotFoundException("Rule was not found.");
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == applicationId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        if (!ApplicationEditingPolicy.CanView(user, application) &&
            !(user.IsInRole(BuilderRoleNames.Developer) && BuilderApplicationCreationPolicy.CanGenerateForTenant(user, tenantId, out _)))
            throw new UnauthorizedAccessException("You cannot view rule history for this application.");
        return await db.RuleVersions.AsNoTracking().Where(x => x.TenantId == tenantId &&
                x.ApplicationId == applicationId && x.RuleId == ruleId)
            .OrderByDescending(x => x.Revision).Take(100)
            .Select(x => new RuleVersionSummary(x.Id, x.RuleId, x.Revision, x.Key, x.Name,
                x.DefinitionJson, x.Enabled, x.ChangeType, x.CreatedAt, x.CreatedByUserId))
            .ToListAsync(token);
    }

    /// <summary>
    /// Restores a rule to a specified historical revision and creates a new rule version.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the rule.</param>
    /// <param name="ruleId">The identifier of the rule to restore.</param>
    /// <param name="revision">The revision number of the rule version to restore.</param>
    /// <param name="expectedVersion">The rule version expected before restoration, or zero to skip the version check.</param>
    /// <param name="user">The principal performing the restoration.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The restored and updated rule.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when the rule or requested rule version is not found.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the expected rule version does not match, the snapshot key conflicts with another rule, or the
    /// snapshot definition is invalid.</exception>
    public async Task<BuilderRule> RestoreVersionAsync(Guid tenantId, Guid ruleId, int revision,
        int expectedVersion, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var rule = await db.Rules.SingleOrDefaultAsync(x => x.Id == ruleId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Rule was not found.");
        await EnsureCanManageRulesAsync(user, tenantId, rule.ApplicationId, token);
        if (expectedVersion > 0 && rule.Version != expectedVersion)
            throw new InvalidOperationException("The rule was changed by another user. Reload it before restoring a version.");
        var snapshot = await db.RuleVersions.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId &&
            x.ApplicationId == rule.ApplicationId && x.RuleId == ruleId && x.Revision == revision, token)
            ?? throw new KeyNotFoundException("Rule version was not found.");
        if (await db.Rules.AnyAsync(x => x.TenantId == tenantId && x.ApplicationId == rule.ApplicationId &&
            x.Id != ruleId && x.Key == snapshot.Key, token))
            throw new InvalidOperationException("Another rule now uses the key from this revision. Rename that rule before restoring.");
        RulesRuntimeService.ValidateDefinition(snapshot.DefinitionJson);
        var application = await db.Applications.AsNoTracking().SingleAsync(x =>
            x.Id == rule.ApplicationId && x.TenantId == tenantId, token);
        await ValidateObjectFieldReferencesAsync(db, application, snapshot.DefinitionJson, token);
        await ValidateActionReferencesAsync(db, tenantId, rule.ApplicationId, snapshot.DefinitionJson, token);
        var actorId = ApplicationEditingPolicy.UserId(user);
        rule.Key = snapshot.Key; rule.Name = snapshot.Name; rule.DefinitionJson = snapshot.DefinitionJson;
        rule.Enabled = false; rule.Version++; rule.UpdatedAt = DateTimeOffset.UtcNow; rule.UpdatedByUserId = actorId;
        db.RuleVersions.Add(CreateVersion(rule, rule.Version, $"restored:{revision}", actorId));
        await db.SaveChangesAsync(token);
        await RecordAudit(tenantId, "rule.version.restored", rule.Id, token);
        return rule;
    }

    /// <summary>
    /// Deletes a rule and records the deletion.
    /// </summary>
    /// <remarks>The caller must have permission to manage rules for the tenant.</remarks>
    /// <param name="tenantId">The tenant that owns the rule.</param>
    /// <param name="ruleId">The identifier of the rule to delete.</param>
    /// <param name="user">The user requesting the deletion.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns><see langword="true"/> if the rule was deleted; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> DeleteAsync(Guid tenantId, Guid ruleId, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var rule = await db.Rules.SingleOrDefaultAsync(x => x.Id == ruleId && x.TenantId == tenantId, token);
        if (rule is null) return false;
        await EnsureCanManageRulesAsync(user, tenantId, rule.ApplicationId, token);
        var actorId = ApplicationEditingPolicy.UserId(user);
        if (!await db.RuleVersions.AnyAsync(x => x.TenantId == tenantId && x.RuleId == ruleId && x.Revision == rule.Version, token))
            db.RuleVersions.Add(CreateVersion(rule, rule.Version, "baseline", actorId));
        rule.Version++;
        rule.UpdatedAt = DateTimeOffset.UtcNow;
        rule.UpdatedByUserId = actorId;
        db.RuleVersions.Add(CreateVersion(rule, rule.Version, "deleted", actorId));
        db.Rules.Remove(rule); await db.SaveChangesAsync(token); await RecordAudit(tenantId, "rule.deleted", ruleId, token); return true;
    }

    /// <summary>
    /// Evaluates a rule against the supplied JSON data for an application tenant.
    /// </summary>
    /// <remarks>An evaluation is not performed when the rule is disabled.</remarks>
    /// <param name="tenantId">The identifier of the tenant that owns the rule.</param>
    /// <param name="ruleId">The identifier of the rule to evaluate.</param>
    /// <param name="dataJson">The JSON data to evaluate against the rule definition.</param>
    /// <param name="user">The principal requesting rule evaluation.</param>
    /// <param name="token">A cancellation token that can stop the evaluation.</param>
    /// <returns>The rule evaluation response.</returns>
    /// <exception cref="KeyNotFoundException">The rule or its application was not found for the specified tenant.</exception>
    /// <exception cref="UnauthorizedAccessException">The principal cannot view or evaluate rules for the application.</exception>
    public async Task<EvaluateRulesResponse> EvaluateAsync(Guid tenantId, Guid ruleId, string dataJson, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var rule = await db.Rules.AsNoTracking().SingleOrDefaultAsync(x => x.Id == ruleId && x.TenantId == tenantId, token) ?? throw new KeyNotFoundException("Rule was not found.");
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == rule.ApplicationId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        if (!ApplicationEditingPolicy.CanView(user, application) &&
            !(user.IsInRole(BuilderRoleNames.Developer) && BuilderApplicationCreationPolicy.CanGenerateForTenant(user, tenantId, out _)))
            throw new UnauthorizedAccessException("You cannot evaluate rules for this application.");
        if (!rule.Enabled) return new EvaluateRulesResponse(false, ["The rule is disabled."]);
        return await runtime.EvaluateAsync(new EvaluateRulesRequest(tenantId, rule.DefinitionJson, dataJson), user, token);
    }

    /// <summary>
    /// Executes a rule for the specified tenant and queues the resulting actions.
    /// </summary>
    /// <param name="request">The rule execution request.</param>
    /// <param name="user">The claims principal executing the rule.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The rule evaluation response.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when the requested rule does not exist.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the rule contains a record field update action that must execute from a persisted record event.</exception>
    public async Task<EvaluateRulesResponse> ExecuteAsync(ExecuteRuleRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var rule = await db.Rules.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.RuleId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Rule was not found.");
        await EnsureCanManageRulesAsync(user, request.TenantId, rule.ApplicationId, token);
        if (!rule.Enabled) return new EvaluateRulesResponse(false, ["The rule is disabled."]);
        using (var definition = JsonDocument.Parse(rule.DefinitionJson))
        {
            if (definition.RootElement.TryGetProperty("actions", out var configuredActions) &&
                configuredActions.ValueKind == JsonValueKind.Array && configuredActions.EnumerateArray().Any(action =>
                    action.ValueKind == JsonValueKind.Object && action.TryGetProperty("type", out var type) &&
                    type.ValueKind == JsonValueKind.String && string.Equals(type.GetString(), "record.field.set", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Rules with record.field.set actions can only execute from a persisted record event; use an actual record create/update to run them.");
        }
        var result = await runtime.EvaluateAsync(
            new EvaluateRulesRequest(request.TenantId, rule.DefinitionJson, request.DataJson), user, token);
        if (!result.Matched || result.Actions is null || result.Actions.Count == 0) return result;
        Guid? recordId = null;
        try
        {
            using var data = JsonDocument.Parse(request.DataJson);
            if (data.RootElement.TryGetProperty("recordId", out var record) && Guid.TryParse(record.ToString(), out var parsed)) recordId = parsed;
        }
        catch (JsonException) { /* EvaluateAsync has already returned the input validation error. */ }
        await QueueActionsAsync(rule.Id, rule.ApplicationId, request.TenantId, null, recordId, request.DataJson, rule.DefinitionJson,
            ApplicationEditingPolicy.UserId(user), token);
        await RecordAudit(request.TenantId, "rules.actions.queued", request.RuleId, token);
        return result;
    }

    /// <summary>
    /// Queues the actions defined for a rule execution and enqueues each queued platform event.
    /// </summary>
    /// <param name="ruleId">The identifier of the rule.</param>
    /// <param name="applicationId">The identifier of the application.</param>
    /// <param name="tenantId">The identifier of the tenant.</param>
    /// <param name="objectId">The identifier of the related object, when available.</param>
    /// <param name="recordId">The identifier of the related record, when available.</param>
    /// <param name="dataJson">The JSON data associated with the rule trigger.</param>
    /// <param name="definitionJson">The JSON rule definition containing the actions to queue.</param>
    /// <param name="triggeredByUserId">The identifier of the user who triggered the rule, when available.</param>
    /// <param name="token">A cancellation token for the asynchronous operation.</param>
    /// <param name="triggerOutboxId">The identifier of the trigger outbox event used to deduplicate queued actions.</param>
    /// <returns>A task that represents the asynchronous queueing operation.</returns>
    private async Task QueueActionsAsync(Guid ruleId, Guid applicationId, Guid tenantId, Guid? objectId, Guid? recordId,
        string dataJson, string definitionJson, string? triggeredByUserId, CancellationToken token,
        Guid? triggerOutboxId = null)
    {
        using var definition = JsonDocument.Parse(definitionJson);
        if (!definition.RootElement.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array) return;

        // Validate and materialize every payload before persisting any action, so a
        // bad later action cannot leave a partially queued rule execution.
        var pending = actions.EnumerateArray().Select((action, index) =>
        {
            var type = action.ValueKind == JsonValueKind.String ? action.GetString()! : action.GetProperty("type").GetString()!;
            return new BuilderPlatformEvent
            {
                Id = triggerOutboxId is Guid triggerId
                    ? DeterministicEventId($"rule-action:{triggerId:N}:{ruleId:N}:{index}")
                    : Guid.CreateVersion7(),
                TenantId = tenantId,
                ApplicationId = applicationId,
                RuleId = ruleId,
                Type = type,
                Status = PlatformEventStatus.Queued,
                PayloadJson = BuildActionPayload(action, ruleId, applicationId, objectId, recordId, dataJson, definition.RootElement, triggeredByUserId)
            };
        }).ToArray();
        if (pending.Length == 0) return;

        if (triggerOutboxId is not null)
        {
            var pendingIds = pending.Select(value => value.Id).ToArray();
            var existingIds = await db.PlatformEvents.IgnoreQueryFilters().AsNoTracking()
                .Where(value => value.TenantId == tenantId && pendingIds.Contains(value.Id))
                .Select(value => value.Id).ToHashSetAsync(token);
            pending = pending.Where(value => !existingIds.Contains(value.Id)).ToArray();
            if (pending.Length == 0) return;
        }

        db.PlatformEvents.AddRange(pending);
        await db.SaveChangesAsync(token);
        foreach (var evt in pending)
            await queue.Enqueue(new PlatformEvent(evt.Id, evt.TenantId, evt.Type, evt.PayloadJson, evt.CreatedAt), token);
    }

    /// <summary>
    /// Creates a deterministic <see cref="Guid"/> from an identity.
    /// </summary>
    /// <param name="identity">The identity used to generate the GUID.</param>
    /// <returns>A deterministic GUID derived from the SHA-256 hash of the UTF-8 representation of <paramref name="identity"/>.</returns>
    private static Guid DeterministicEventId(string identity) => new(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));

    /// <summary>
    /// Builds a serialized payload for a supported rule action.
    /// </summary>
    /// <param name="action">The rule action configuration.</param>
    /// <param name="ruleId">The identifier of the rule.</param>
    /// <param name="applicationId">The identifier of the application.</param>
    /// <param name="objectId">The identifier of the target data object.</param>
    /// <param name="recordId">The identifier of the triggering record.</param>
    /// <param name="dataJson">The JSON payload data associated with the rule execution.</param>
    /// <param name="definition">The rule definition containing fallback configuration.</param>
    /// <param name="triggeredByUserId">The identifier of the user who triggered the rule.</param>
    /// <returns>A JSON-serialized payload for the rule action.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a required record or object binding is missing, or the action type is unsupported.</exception>
    private static string BuildActionPayload(JsonElement action, Guid ruleId, Guid applicationId, Guid? objectId, Guid? recordId,
        string dataJson, JsonElement definition, string? triggeredByUserId)
    {
        if (action.ValueKind == JsonValueKind.String)
            return JsonSerializer.Serialize(new { ruleId, objectId, recordId, data = dataJson });

        var configuredRecordId = action.TryGetProperty("recordId", out var recordNode) && Guid.TryParse(recordNode.ToString(), out var configured)
            ? configured : recordId;
        var type = action.GetProperty("type").GetString();
        if (string.Equals(type, "notification.send", StringComparison.OrdinalIgnoreCase))
            return JsonSerializer.Serialize(new
            {
                ruleId, objectId, recordId, data = dataJson,
                recipientId = action.TryGetProperty("recipientId", out var recipientId) ? recipientId.GetString() : null,
                recipientField = action.TryGetProperty("recipientField", out var recipientField) ? recipientField.GetString() : null,
                title = action.GetProperty("title").GetString(),
                message = action.GetProperty("message").GetString(),
                type = action.TryGetProperty("notificationType", out var notificationType) ? notificationType.GetString() : null,
                actionUrl = action.TryGetProperty("actionUrl", out var actionUrl) ? actionUrl.GetString() : null
            });

        if (string.Equals(type, "workflow.start", StringComparison.OrdinalIgnoreCase))
        {
            if (configuredRecordId is null)
                throw new InvalidOperationException("A workflow.start rule action needs a recordId or record data containing a valid recordId.");
            return JsonSerializer.Serialize(new { ruleId, objectId, recordId = configuredRecordId, data = dataJson,
                workflowId = action.GetProperty("workflowId").GetString(), triggeredByUserId });
        }

        if (string.Equals(type, "record.field.set", StringComparison.OrdinalIgnoreCase))
        {
            var targetRecordId = configuredRecordId ?? recordId;
            var targetObjectId = objectId;
            if (targetObjectId is null && definition.TryGetProperty("objectId", out var objectNode) &&
                Guid.TryParse(objectNode.ToString(), out var configuredObjectId)) targetObjectId = configuredObjectId;
            if (targetRecordId is null || targetObjectId is null)
                throw new InvalidOperationException("A record.field.set action requires a bound data object and the triggering record.");
            return JsonSerializer.Serialize(new
            {
                ruleId, applicationId, objectId = targetObjectId, recordId = targetRecordId,
                field = action.GetProperty("field").GetString(), value = action.GetProperty("value"),
                triggeredByUserId
            });
        }

        throw new InvalidOperationException($"Rule action '{type}' is not supported.");
    }

    /// <summary>
    /// Records an audit event for a rule.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant associated with the audit event.</param>
    /// <param name="eventType">The type of audit event to record.</param>
    /// <param name="ruleId">The identifier of the rule associated with the audit event.</param>
    /// <param name="token">A token that can cancel the audit operation.</param>
    /// <returns>A task that represents the asynchronous audit operation.</returns>
    private Task RecordAudit(Guid tenantId, string eventType, Guid ruleId, CancellationToken token) =>
        audit.Record(new CreateAuditEventRequest(tenantId, eventType, "rule", ruleId, null), accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal(), accessor.HttpContext?.TraceIdentifier, token);

    /// <summary>
    /// Creates a version snapshot of a builder rule.
    /// </summary>
    /// <param name="rule">The builder rule to snapshot.</param>
    /// <param name="revision">The revision number assigned to the version.</param>
    /// <param name="changeType">The type of change represented by the version.</param>
    /// <param name="actorId">The identifier of the user who created the version, or null.</param>
    /// <returns>A new builder rule version containing the rule snapshot and change metadata.</returns>
    public static BuilderRuleVersion CreateVersion(BuilderRule rule, int revision, string changeType, string? actorId) => new()
    {
        TenantId = rule.TenantId,
        RuleId = rule.Id,
        ApplicationId = rule.ApplicationId,
        Revision = revision,
        Key = rule.Key,
        Name = rule.Name,
        DefinitionJson = rule.DefinitionJson,
        Enabled = rule.Enabled,
        ChangeType = changeType,
        CreatedByUserId = actorId
    };
     
    /// <summary>
    /// Ensures the specified application belongs to the tenant and verifies that the user can manage its rules.
    /// </summary>
    /// <param name="user">The claims principal requesting rule management.</param>
    /// <param name="tenantId">The identifier of the tenant that owns the application.</param>
    /// <param name="applicationId">The identifier of the application whose rules are being managed.</param>
    /// <param name="token">A cancellation token that cancels the operation.</param>
    /// <returns>A task that represents the asynchronous authorization operation.</returns>
    /// <exception cref="KeyNotFoundException">The application was not found for the specified tenant.</exception>
    private async Task EnsureCanManageRulesAsync(System.Security.Claims.ClaimsPrincipal user, Guid tenantId,
        Guid applicationId, CancellationToken token)
    {
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == applicationId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        EnsureCanManageRules(user, application);
    }

    /// <summary>
    /// Ensures the user is authorized to manage rule definitions for the application.
    /// </summary>
    /// <param name="user">The user whose permissions are checked.</param>
    /// <param name="application">The application whose rule definitions are managed.</param>
    /// <exception cref="UnauthorizedAccessException">The user is not authorized to change rule definitions for the application.</exception>
    private static void EnsureCanManageRules(System.Security.Claims.ClaimsPrincipal user, BuilderApplication application)
    {
        if (ApplicationEditingPolicy.CanEdit(user, application) ||
            user.IsInRole(BuilderRoleNames.Developer) &&
            BuilderApplicationCreationPolicy.CanGenerateForTenant(user, application.TenantId, out _)) return;
        throw new UnauthorizedAccessException("You cannot change rule definitions for this application.");
    }

    /// <summary>
    /// Validates that an object's field references in a rule definition belong to the specified application and tenant.
    /// </summary>
    /// <param name="db">The builder database context.</param>
    /// <param name="application">The builder application that owns the rule.</param>
    /// <param name="definitionJson">The JSON document containing the rule's object and field references.</param>
    /// <param name="token">The token used to cancel asynchronous operations.</param>
    /// <returns>A task that represents the asynchronous validation operation.</returns>
    /// <exception cref="ArgumentException">Thrown when the referenced data object does not belong to the specified application and tenant.</exception>
    internal static async Task ValidateObjectFieldReferencesAsync(BuilderDbContext db, BuilderApplication application, string definitionJson,
        CancellationToken token)
    {
        using var definition = JsonDocument.Parse(definitionJson);
        var root = definition.RootElement;
        if (!root.TryGetProperty("objectId", out var objectIdNode)) return; // Keep existing unbound definitions compatible.
        if (objectIdNode.ValueKind != JsonValueKind.String || !Guid.TryParse(objectIdNode.GetString(), out var objectId) ||
            !await db.Objects.AnyAsync(x => x.Id == objectId && x.ApplicationId == application.Id &&
                x.TenantId == application.TenantId, token))
            throw new ArgumentException("The rule's data object must belong to this application and tenant.");

        var fields = await db.Fields.AsNoTracking().Where(x => x.ObjectId == objectId && x.TenantId == application.TenantId)
            .Select(x => new { x.Key, x.Type }).ToListAsync(token);
        var fieldTypes = fields.ToDictionary(x => x.Key, x => x.Type, StringComparer.Ordinal);
        RulesRuntimeService.ValidateFieldCompatibility(definitionJson, fieldTypes);
    }

    /// <summary>
    /// Validates the workflow, field, and notification action references in a rule definition.
    /// </summary>
    /// <param name="db">The builder database context used to verify referenced entities.</param>
    /// <param name="tenantId">The identifier of the tenant that owns the rule.</param>
    /// <param name="applicationId">The identifier of the application that owns the rule.</param>
    /// <param name="definitionJson">The JSON representation of the rule definition.</param>
    /// <param name="token">The cancellation token for asynchronous database operations.</param>
    /// <returns>A task that completes after all action references are validated.</returns>
    /// <exception cref="ArgumentException">An action references a workflow, data field, or application user that is not valid for the rule and tenant.</exception>
    internal static async Task ValidateActionReferencesAsync(BuilderDbContext db, Guid tenantId,
        Guid applicationId, string definitionJson, CancellationToken token)
    {
        using var definition = JsonDocument.Parse(definitionJson);
        if (!definition.RootElement.TryGetProperty("actions", out var actions)) return;
        foreach (var action in actions.EnumerateArray())
        {
            if (action.ValueKind != JsonValueKind.Object || !action.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String)
                continue;
            if (string.Equals(type.GetString(), "workflow.start", StringComparison.OrdinalIgnoreCase))
            {
                var workflowId = action.TryGetProperty("workflowId", out var workflowNode) &&
                    workflowNode.ValueKind == JsonValueKind.String && Guid.TryParse(workflowNode.GetString(), out var parsedWorkflowId)
                    ? parsedWorkflowId
                    : Guid.Empty;
                if (workflowId == Guid.Empty || !await db.Workflows.IgnoreQueryFilters().AnyAsync(workflow =>
                        workflow.Id == workflowId && workflow.TenantId == tenantId &&
                        workflow.ApplicationId == applicationId && workflow.Status == DefinitionStatus.Published, token))
                    throw new ArgumentException("A workflow.start action must reference a published workflow in the same application.");
                continue;
            }
            if (string.Equals(type.GetString(), "record.field.set", StringComparison.OrdinalIgnoreCase))
            {
                var objectId = definition.RootElement.TryGetProperty("objectId", out var objectNode) &&
                    Guid.TryParse(objectNode.ToString(), out var parsedObjectId) ? parsedObjectId : Guid.Empty;
                var fieldKey = action.TryGetProperty("field", out var fieldNode) && fieldNode.ValueKind == JsonValueKind.String
                    ? fieldNode.GetString() : null;
                if (objectId == Guid.Empty || string.IsNullOrWhiteSpace(fieldKey))
                    throw new ArgumentException("A record.field.set action requires a rule bound to a data object and a valid field.");
                var field = await db.Fields.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(field =>
                    field.TenantId == tenantId && field.ObjectId == objectId && field.Key == fieldKey &&
                    field.RecordState == RecordState.Active, token);
                if (field is null || field.ReadOnly || FormRuntimeService.IsCalculated(field))
                    throw new ArgumentException("A record.field.set action must target an existing writable field on the rule's data object.");
                RulesRuntimeService.ValidateActionValue(field.Type, action.GetProperty("value"), $"actions[{fieldKey}]");
                continue;
            }
            if (!string.Equals(type.GetString(), "notification.send", StringComparison.OrdinalIgnoreCase)) continue;
            if (action.TryGetProperty("recipientField", out var recipientFieldNode))
            {
                var objectId = definition.RootElement.TryGetProperty("objectId", out var objectNode) &&
                    Guid.TryParse(objectNode.ToString(), out var parsedObjectId) ? parsedObjectId : Guid.Empty;
                var fieldKey = recipientFieldNode.ValueKind == JsonValueKind.String ? recipientFieldNode.GetString() : null;
                if (objectId == Guid.Empty || string.IsNullOrWhiteSpace(fieldKey) ||
                    !await db.Fields.IgnoreQueryFilters().AnyAsync(field => field.TenantId == tenantId &&
                        field.ObjectId == objectId && field.Key == fieldKey && field.Type == BuilderFieldType.User, token))
                    throw new ArgumentException("A notification recipientField must reference a User field on the rule's data object.");
                continue;
            }
            if (!action.TryGetProperty("recipientId", out var recipientNode) || recipientNode.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(recipientNode.GetString(), out var recipientId) ||
                !await db.ApplicationUsers.IgnoreQueryFilters().AnyAsync(x => x.Id == recipientId &&
                    x.TenantId == tenantId && x.IsActive && x.RecordState == RecordState.Active, token))
                throw new ArgumentException("A notification action must target an active application user in this tenant.");
        }
    }
}
