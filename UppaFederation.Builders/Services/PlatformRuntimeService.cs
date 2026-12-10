namespace UppaFederation.Builders.Services;

public sealed class PlatformRuntimeService(BuilderDbContext db)
{
    /// <summary>
    /// Adds a workflow transition.
    /// </summary>
    /// <param name="r">The workflow transition details.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>The created workflow transition.</returns>
    /// <exception cref="KeyNotFoundException">The workflow does not exist for the specified tenant.</exception>
    /// <exception cref="ArgumentException">Required transition fields are missing or the condition JSON is invalid.</exception>
    public async Task<BuilderWorkflowTransition> AddTransition(CreateWorkflowTransitionRequest r, CancellationToken t)
    {
        if (!await db.Workflows.AnyAsync(x => x.Id == r.WorkflowId && x.TenantId == r.TenantId, t)) throw new KeyNotFoundException("Workflow was not found.");
        if (string.IsNullOrWhiteSpace(r.FromState) || string.IsNullOrWhiteSpace(r.ToState) || string.IsNullOrWhiteSpace(r.Action)) throw new ArgumentException("Workflow transition states and action are required.");
        if (!string.IsNullOrWhiteSpace(r.ConditionJson)) try { using var _ = JsonDocument.Parse(r.ConditionJson); } catch (JsonException) { throw new ArgumentException("ConditionJson must be valid JSON."); }
        var e = new BuilderWorkflowTransition { TenantId = r.TenantId, WorkflowId = r.WorkflowId, FromState = r.FromState.Trim(), ToState = r.ToState.Trim(), Action = r.Action.Trim(), ConditionJson = r.ConditionJson };
        db.WorkflowTransitions.Add(e); await db.SaveChangesAsync(t); return e;
    }

    /// <summary>
    /// Creates a report for an application and tenant.
    /// </summary>
    /// <param name="r">The report creation request.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>The created builder report.</returns>
    /// <exception cref="KeyNotFoundException">The application or data object was not found for the specified tenant and application.</exception>
    /// <exception cref="ArgumentException">The report key or name is missing or exceeds its supported length.</exception>
    /// <exception cref="InvalidOperationException">A report with the same key already exists in the application.</exception>
    public async Task<BuilderReport> AddReport(CreateReportRequest r, CancellationToken t)
    {
        if (!await db.Applications.AnyAsync(x => x.Id == r.ApplicationId && x.TenantId == r.TenantId, t))
            throw new KeyNotFoundException("Application was not found for this tenant.");
        var dataObject = await db.Objects.Include(x => x.Fields).SingleOrDefaultAsync(x =>
            x.Id == r.ObjectId && x.ApplicationId == r.ApplicationId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Data object was not found for this application.");
        if (string.IsNullOrWhiteSpace(r.Key) || r.Key.Trim().Length > 160 ||
            string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 300)
            throw new ArgumentException("Report key and name are required and must be within supported limits.");
        var key = r.Key.Trim();
        if (await db.Reports.AnyAsync(x => x.TenantId == r.TenantId && x.ApplicationId == r.ApplicationId && x.Key == key, t))
            throw new InvalidOperationException("A report with this key already exists in the application.");
        var definition = ReportDefinitionService.Parse(r.DefinitionJson);
        ReportDefinitionService.ValidateFields(definition, dataObject.Fields);
        var e = new BuilderReport { TenantId = r.TenantId, ApplicationId = r.ApplicationId,
            ObjectId = r.ObjectId, Key = key, Name = r.Name.Trim(), DefinitionJson = r.DefinitionJson };
        db.Reports.Add(e);
        await db.SaveChangesAsync(t);
        return e;
    }

    /// <summary>
    /// Adds a dashboard to an application.
    /// </summary>
    /// <param name="r">The dashboard creation details.</param>
    /// <param name="user">The principal requesting the dashboard creation.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>The newly created dashboard.</returns>
    /// <exception cref="KeyNotFoundException">The application was not found for the tenant.</exception>
    /// <exception cref="UnauthorizedAccessException">The principal cannot edit dashboards in the application.</exception>
    /// <exception cref="ArgumentException">The dashboard key, name, or layout is invalid.</exception>
    /// <exception cref="InvalidOperationException">A dashboard with the specified key already exists in the application.</exception>
    public async Task<BuilderDashboard> AddDashboard(CreateDashboardRequest r, ClaimsPrincipal user, CancellationToken t)
    {
        var app = await db.Applications.SingleOrDefaultAsync(x => x.Id == r.ApplicationId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot edit dashboards in this application.");
        if (string.IsNullOrWhiteSpace(r.Key) || r.Key.Trim().Length > 160 || string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 300)
            throw new ArgumentException("Dashboard key and name are required and must be within supported limits.");
        if (string.IsNullOrWhiteSpace(r.LayoutJson) || r.LayoutJson.Length > 100_000)
            throw new ArgumentException("Dashboard layout is required and must be no larger than 100 KB.");
        try { using var layout = JsonDocument.Parse(r.LayoutJson); if (layout.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Dashboard layout must be a JSON object."); }
        catch (JsonException ex) { throw new ArgumentException("Dashboard layout must be valid JSON.", ex); }
        if (await db.Dashboards.AnyAsync(x => x.TenantId == r.TenantId && x.ApplicationId == r.ApplicationId && x.Key == r.Key.Trim(), t))
            throw new InvalidOperationException("A dashboard with this key already exists in the application.");
        var dashboard = new BuilderDashboard { TenantId = r.TenantId, ApplicationId = r.ApplicationId,
            Key = r.Key.Trim(), Name = r.Name.Trim(), LayoutJson = r.LayoutJson };
        db.Dashboards.Add(dashboard); await db.SaveChangesAsync(t); return dashboard;
    }

    /// <summary>
    /// Adds a widget to a dashboard.
    /// </summary>
    /// <param name="r">The dashboard widget creation request.</param>
    /// <param name="user">The principal requesting the widget creation.</param>
    /// <param name="t">The token to monitor for cancellation requests.</param>
    /// <returns>The created dashboard widget.</returns>
    /// <exception cref="KeyNotFoundException">The dashboard or its application was not found.</exception>
    /// <exception cref="UnauthorizedAccessException">The principal is not authorized to edit dashboards in the application.</exception>
    /// <exception cref="ArgumentException">The widget key, configuration, type, data object, field, or sort order is invalid.</exception>
    /// <exception cref="InvalidOperationException">A widget with the same key already exists in the dashboard.</exception>
    public async Task<BuilderDashboardWidget> AddWidget(CreateDashboardWidgetRequest r, ClaimsPrincipal user, CancellationToken t)
    {
        var dashboard = await db.Dashboards.SingleOrDefaultAsync(x => x.Id == r.DashboardId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Dashboard was not found.");
        var app = await db.Applications.SingleOrDefaultAsync(x => x.Id == dashboard.ApplicationId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Application was not found for this dashboard.");
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot edit dashboards in this application.");
        if (string.IsNullOrWhiteSpace(r.Key) || r.Key.Trim().Length > 160 || string.IsNullOrWhiteSpace(r.Type) ||
            string.IsNullOrWhiteSpace(r.ConfigurationJson) || r.ConfigurationJson.Length > 32_000 || r.SortOrder < 0)
            throw new ArgumentException("Widget key, configuration size, or sort order is invalid.");
        var type = r.Type.Trim().ToLowerInvariant();
        if (type is not ("record-count" or "sum" or "average" or "min" or "max" or "bar-chart" or "table"))
            throw new ArgumentException("Dashboard widget type is not supported by the runtime.");
        JsonDocument configuration;
        try { configuration = JsonDocument.Parse(r.ConfigurationJson); }
        catch (JsonException ex) { throw new ArgumentException("ConfigurationJson must be valid JSON.", ex); }
        using (configuration)
        {
            var root = configuration.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("objectId", out var objectNode) ||
                objectNode.ValueKind != JsonValueKind.String || !Guid.TryParse(objectNode.GetString(), out var objectId) ||
                !await db.Objects.AnyAsync(x => x.Id == objectId && x.ApplicationId == dashboard.ApplicationId && x.TenantId == r.TenantId, t))
                throw new ArgumentException("Widget data object must belong to this dashboard's application and tenant.");
            var objectFields = await db.Fields.AsNoTracking().Where(field => field.TenantId == r.TenantId &&
                field.ObjectId == objectId).ToListAsync(t);
            var filters = DashboardWidgetFilters.Parse(root);
            DashboardWidgetFilters.Validate(filters, objectFields);
            if (type == "table")
            {
                var tableFields = DashboardWidgetFilters.ParseTableFields(root);
                if (tableFields.Any(key => objectFields.All(field => !string.Equals(field.Key, key, StringComparison.OrdinalIgnoreCase))))
                    throw new ArgumentException("A table field was not found on the selected data object.");
            }
            if (type is "bar-chart" or "sum" or "average" or "min" or "max")
            {
                if (!root.TryGetProperty("field", out var fieldNode) || fieldNode.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(fieldNode.GetString()))
                    throw new ArgumentException("Metric widgets require a field key.");
                var field = objectFields.SingleOrDefault(x => x.Key == fieldNode.GetString());
                if (field is null) throw new ArgumentException("Metric field was not found on the selected data object.");
                if (field.Type is not (BuilderFieldType.Integer or BuilderFieldType.Decimal))
                    throw new ArgumentException("Metric widgets require an integer or decimal field.");
            }
            if (type == "bar-chart")
            {
                if (!root.TryGetProperty("groupBy", out var groupByNode) || groupByNode.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(groupByNode.GetString()))
                    throw new ArgumentException("Bar charts require a groupBy field key.");
                DashboardWidgetFilters.ValidateGroupField(groupByNode.GetString()!, objectFields);
            }
        }
        if (await db.DashboardWidgets.AnyAsync(x => x.TenantId == r.TenantId && x.DashboardId == r.DashboardId && x.Key == r.Key.Trim(), t))
            throw new InvalidOperationException("A widget with this key already exists in the dashboard.");
        var widget = new BuilderDashboardWidget { TenantId = r.TenantId, DashboardId = r.DashboardId,
            Key = r.Key.Trim(), Type = type, ConfigurationJson = r.ConfigurationJson, SortOrder = r.SortOrder };
        db.DashboardWidgets.Add(widget); await db.SaveChangesAsync(t); return widget;
    }

    /// <summary>
    /// Deletes a dashboard owned by the specified tenant.
    /// </summary>
    /// <param name="dashboardId">The identifier of the dashboard to delete.</param>
    /// <param name="tenantId">The identifier of the tenant that owns the dashboard.</param>
    /// <param name="user">The principal requesting the deletion.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns><see langword="true"/> if the dashboard is deleted; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="UnauthorizedAccessException">The principal is not authorized to edit dashboards in the dashboard's application.</exception>
    public async Task<bool> DeleteDashboard(Guid dashboardId, Guid tenantId, ClaimsPrincipal user, CancellationToken t)
    {
        var dashboard = await db.Dashboards.SingleOrDefaultAsync(x => x.Id == dashboardId && x.TenantId == tenantId, t);
        if (dashboard is null) return false;
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dashboard.ApplicationId && x.TenantId == tenantId, t);
        if (app is null) return false;
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot edit dashboards in this application.");
        db.Dashboards.Remove(dashboard);
        await db.SaveChangesAsync(t);
        return true;
    }

    /// <summary>
    /// Updates an existing dashboard.
    /// </summary>
    /// <param name="dashboardId">The dashboard identifier.</param>
    /// <param name="request">The dashboard update values.</param>
    /// <param name="user">The principal requesting the update.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>The updated dashboard.</returns>
    /// <exception cref="KeyNotFoundException">The dashboard or its application was not found.</exception>
    /// <exception cref="UnauthorizedAccessException">The user cannot edit dashboards in the application.</exception>
    /// <exception cref="ArgumentException">The key, name, or layout is invalid or exceeds supported limits.</exception>
    /// <exception cref="InvalidOperationException">A dashboard with the specified key already exists in the application.</exception>
    public async Task<BuilderDashboard> UpdateDashboard(Guid dashboardId, UpdateDashboardRequest request,
        ClaimsPrincipal user, CancellationToken t)
    {
        var dashboard = await db.Dashboards.SingleOrDefaultAsync(x => x.Id == dashboardId && x.TenantId == request.TenantId, t)
            ?? throw new KeyNotFoundException("Dashboard was not found.");
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dashboard.ApplicationId && x.TenantId == request.TenantId, t)
            ?? throw new KeyNotFoundException("Application was not found for this dashboard.");
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot edit dashboards in this application.");
        if (string.IsNullOrWhiteSpace(request.Key) || request.Key.Trim().Length > 160 || string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 300)
            throw new ArgumentException("Dashboard key and name are required and must be within supported limits.");
        if (string.IsNullOrWhiteSpace(request.LayoutJson) || request.LayoutJson.Length > 100_000)
            throw new ArgumentException("Dashboard layout is required and must be no larger than 100 KB.");
        try { using var layout = JsonDocument.Parse(request.LayoutJson); if (layout.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Dashboard layout must be a JSON object."); }
        catch (JsonException ex) { throw new ArgumentException("Dashboard layout must be valid JSON.", ex); }
        if (await db.Dashboards.AnyAsync(x => x.TenantId == request.TenantId && x.ApplicationId == dashboard.ApplicationId &&
            x.Id != dashboardId && x.Key == request.Key.Trim(), t))
            throw new InvalidOperationException("A dashboard with this key already exists in the application.");
        dashboard.Key = request.Key.Trim(); dashboard.Name = request.Name.Trim(); dashboard.LayoutJson = request.LayoutJson;
        dashboard.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(t);
        return dashboard;
    }

    /// <summary>
    /// Deletes a dashboard widget for the specified tenant.
    /// </summary>
    /// <param name="widgetId">The identifier of the dashboard widget to delete.</param>
    /// <param name="tenantId">The identifier of the tenant that owns the widget.</param>
    /// <param name="user">The user requesting the deletion.</param>
    /// <param name="t">A cancellation token that can be used to cancel the operation.</param>
    /// <returns><see langword="true"/> when the widget is deleted; otherwise, <see langword="false"/> when the widget,
    /// dashboard, or application does not exist.</returns>
    /// <exception cref="UnauthorizedAccessException">The user cannot edit dashboards in the widget's application.</exception>
    public async Task<bool> DeleteDashboardWidget(Guid widgetId, Guid tenantId, ClaimsPrincipal user, CancellationToken t)
    {
        var widget = await db.DashboardWidgets.SingleOrDefaultAsync(x => x.Id == widgetId && x.TenantId == tenantId, t);
        if (widget is null) return false;
        var dashboard = await db.Dashboards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == widget.DashboardId && x.TenantId == tenantId, t);
        if (dashboard is null) return false;
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dashboard.ApplicationId && x.TenantId == tenantId, t);
        if (app is null) return false;
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot edit dashboards in this application.");
        db.DashboardWidgets.Remove(widget);
        await db.SaveChangesAsync(t);
        return true;
    }

    /// <summary>
    /// Updates the sort order of a dashboard widget and normalizes the dashboard's widget order.
    /// </summary>
    /// <param name="widgetId">The identifier of the dashboard widget to reorder.</param>
    /// <param name="request">The tenant and requested sort order for the widget.</param>
    /// <param name="user">The principal used to verify permission to edit the dashboard's application.</param>
    /// <param name="token">A token to observe while waiting for the operation to complete.</param>
    /// <returns>The reordered dashboard widget.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the requested sort order is outside the supported range of 0 through 500.</exception>
    /// <exception cref="KeyNotFoundException">Thrown when the dashboard widget, dashboard, or application cannot be found.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the user cannot edit dashboards in the application.</exception>
    public async Task<BuilderDashboardWidget> UpdateDashboardWidgetOrder(Guid widgetId, UpdateDashboardWidgetOrderRequest request,
        ClaimsPrincipal user, CancellationToken token)
    {
        if (request.SortOrder is < 0 or > 500) throw new ArgumentOutOfRangeException(nameof(request.SortOrder), "Widget order is outside the supported range.");
        var widget = await db.DashboardWidgets.SingleOrDefaultAsync(x => x.Id == widgetId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Dashboard widget was not found.");
        var dashboard = await db.Dashboards.SingleOrDefaultAsync(x => x.Id == widget.DashboardId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Dashboard was not found.");
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dashboard.ApplicationId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this dashboard.");
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot edit dashboards in this application.");

        var ordered = await db.DashboardWidgets.Where(x => x.DashboardId == dashboard.Id && x.TenantId == request.TenantId)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.CreatedAt).ToListAsync(token);
        ordered.Remove(widget);
        ordered.Insert(Math.Min(request.SortOrder, ordered.Count), widget);
        for (var index = 0; index < ordered.Count; index++) ordered[index].SortOrder = index;
        dashboard.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return widget;
    }

    /// <summary>
    /// Creates or updates a credential for a connector.
    /// </summary>
    /// <remarks>Existing credentials for the connector and scheme are activated and updated.</remarks>
    /// <param name="r">The credential creation request.</param>
    /// <param name="user">The principal requesting the credential configuration.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>The created or updated connector credential.</returns>
    /// <exception cref="KeyNotFoundException">The connector or its application was not found for the tenant.</exception>
    /// <exception cref="UnauthorizedAccessException">The user cannot edit the application.</exception>
    /// <exception cref="ArgumentException">The secret reference or credential scheme is invalid, or the scheme is incompatible with the connector type.</exception>
    public async Task<BuilderConnectorCredential> AddCredential(CreateCredentialRequest r, ClaimsPrincipal user, CancellationToken t)
    {
        var connector = await db.Connectors.SingleOrDefaultAsync(x => x.Id == r.ConnectorId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Connector was not found for this tenant.");
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == connector.ApplicationId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Application was not found for this integration.");
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot configure credentials for this application.");
        if (string.IsNullOrWhiteSpace(r.SecretReference) || r.SecretReference.Trim().Length > 128 ||
            !System.Text.RegularExpressions.Regex.IsMatch(r.SecretReference.Trim(), "^[A-Za-z0-9][A-Za-z0-9_.-]*$"))
            throw new ArgumentException("Secret reference must be a logical name containing letters, digits, dots, underscores or hyphens.");
        var scheme = r.Scheme.Trim().ToLowerInvariant();
        if (scheme is not ("bearer" or "api-key" or "hmac-sha256")) throw new ArgumentException("Credential scheme must be bearer, api-key, or hmac-sha256.");
        if (string.Equals(connector.Type, "webhook", StringComparison.OrdinalIgnoreCase) != (scheme == "hmac-sha256"))
            throw new ArgumentException("Inbound webhooks require HMAC-SHA256 credentials; outbound REST integrations use bearer or API-key credentials.");
        var credential = await db.ConnectorCredentials.SingleOrDefaultAsync(x => x.TenantId == r.TenantId &&
            x.ConnectorId == r.ConnectorId && x.Scheme == scheme, t);
        if (credential is null)
        {
            credential = new BuilderConnectorCredential { TenantId = r.TenantId, ConnectorId = r.ConnectorId,
                SecretReference = r.SecretReference.Trim(), Scheme = scheme };
            db.ConnectorCredentials.Add(credential);
        }
        else
        {
            credential.SecretReference = r.SecretReference.Trim(); credential.Active = true;
            credential.UpdatedAt = DateTimeOffset.UtcNow; credential.Version++;
        }
        await db.SaveChangesAsync(t); return credential;
    }

    /// <summary>
    /// Revokes a connector credential for an application.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant.</param>
    /// <param name="credentialId">The identifier of the credential.</param>
    /// <param name="user">The user requesting credential revocation.</param>
    /// <param name="t">A token that cancels the operation.</param>
    /// <returns><see langword="true"/> if the credential was revoked; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="UnauthorizedAccessException">The user is not authorized to edit the application.</exception>
    public async Task<bool> RevokeCredential(Guid tenantId, Guid credentialId, ClaimsPrincipal user, CancellationToken t)
    {
        var credential = await db.ConnectorCredentials.SingleOrDefaultAsync(x => x.Id == credentialId && x.TenantId == tenantId, t);
        if (credential is null) return false;
        var connector = await db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.Id == credential.ConnectorId && x.TenantId == tenantId, t);
        if (connector is null) return false;
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == connector.ApplicationId && x.TenantId == tenantId, t);
        if (app is null) return false;
        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot configure credentials for this application.");
        credential.Active = false;
        credential.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(t);
        return true;
    }

    /// <summary>
    /// Adds a feature flag to an application.
    /// </summary>
    /// <remarks>The key is trimmed and compared case-insensitively with existing feature flag keys.</remarks>
    /// <param name="r">The feature flag creation details.</param>
    /// <param name="user">The principal requesting the feature flag.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>The newly created feature flag.</returns>
    /// <exception cref="KeyNotFoundException">Thrown when the application does not exist for the specified tenant.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the principal cannot edit the application.</exception>
    /// <exception cref="ArgumentException">Thrown when a feature flag with the same key already exists in the application.</exception>
    public async Task<BuilderFeatureFlag> AddFeatureFlag(CreateFeatureFlagRequest r, ClaimsPrincipal user, CancellationToken t)
    {
        var app = await db.Applications.SingleOrDefaultAsync(x => x.Id == r.ApplicationId && x.TenantId == r.TenantId, t)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");
        if (!ApplicationEditingPolicy.CanEdit(user, app))
            throw new UnauthorizedAccessException("You cannot configure feature flags for this application.");
        var key = r.Key?.Trim() ?? string.Empty;
        FeatureFlagService.ValidateDefinition(key, r.RulesJson);
        if (await db.FeatureFlags.AnyAsync(x => x.TenantId == r.TenantId && x.ApplicationId == r.ApplicationId &&
                x.Key.ToLower() == key.ToLower(), t))
            throw new ArgumentException("A feature flag with this key already exists in the application.");
        var entity = new BuilderFeatureFlag
        {
            TenantId = r.TenantId,
            ApplicationId = r.ApplicationId,
            Key = key,
            Enabled = r.Enabled,
            RulesJson = string.IsNullOrWhiteSpace(r.RulesJson) ? null : r.RulesJson.Trim()
        };
        db.FeatureFlags.Add(entity);
        await db.SaveChangesAsync(t);
        return entity;
    }

    /// <summary>
    /// Returns the most recently updated records for a tenant and object.
    /// </summary>
    /// <remarks>The field and value filters are applied only when both contain non-whitespace text.</remarks>
    /// <param name="tenantId">The tenant identifier.</param>
    /// <param name="objectId">The object identifier.</param>
    /// <param name="field">An optional field name to match in the record data.</param>
    /// <param name="value">An optional value to match in the record data.</param>
    /// <param name="t">The cancellation token.</param>
    /// <returns>A task containing up to 1,000 matching builder records, ordered by update time descending.</returns>
    public async Task<IReadOnlyList<BuilderRecord>> Report(Guid tenantId, Guid objectId, string? field, string? value, CancellationToken t)
    {
        var q = db.Records.AsNoTracking().Where(x => x.TenantId == tenantId && x.ObjectId == objectId);
        if (!string.IsNullOrWhiteSpace(field) && !string.IsNullOrWhiteSpace(value)) q = q.Where(x => x.DataJson.Contains(field) && x.DataJson.Contains(value));
        return await q.OrderByDescending(x => x.UpdatedAt).Take(1000).ToListAsync(t);
    }

}
