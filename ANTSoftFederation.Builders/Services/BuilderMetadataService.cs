
namespace SorteFederation.Builders.Services;

public sealed class BuilderMetadataService(BuilderDbContext db, TenantRuntimeContextFactory? runtimeContextFactory = null,
    Microsoft.Extensions.Options.IOptions<ScheduledApiOptions>? scheduledApiOptions = null)
{
    private static string IncrementPatchVersion(string version)
    {
        // Older migrations cast integer publish counters to text without
        // converting them to semantic versions. Preserve that patch counter.
        if (version is not null && System.Text.RegularExpressions.Regex.IsMatch(version, @"\A[0-9]+\z"))
            version = $"0.0.{System.Numerics.BigInteger.Parse(version, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        if (string.IsNullOrWhiteSpace(version) || !System.Text.RegularExpressions.Regex.IsMatch(
            version, @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z"))
            throw new InvalidOperationException("Published version must use major.minor.patch, for example 0.0.1.");
        var parts = version.Split('.');
        var patch = System.Numerics.BigInteger.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) + 1;
        return $"{parts[0]}.{parts[1]}.{patch.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    public async Task<BuilderApplication> CreateApplication(CreateApplicationRequest request, CancellationToken token)
    {
        if (request.VersionNo is null || request.VersionNo.Length > 64 || !System.Text.RegularExpressions.Regex.IsMatch(request.VersionNo, @"\A(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\z"))
            throw new ArgumentException("Application version must use major.minor.patch, for example 0.0.1.");
        if (request.PublishedVersion is null || request.PublishedVersion.Length > 64 || !System.Text.RegularExpressions.Regex.IsMatch(request.PublishedVersion, @"\A(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\z"))
            throw new ArgumentException("Initial published version must use major.minor.patch, for example 0.0.1.");

        if (request.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Tenant, application key and name are required.");

        var applicationKey = request.Key.Trim();
        if (await db.Applications.IgnoreQueryFilters().AnyAsync(
                x => x.TenantId == request.TenantId && x.Key == applicationKey, token))
            throw new ApplicationKeyConflictException();

        if (request.Icon is { Length: > 0 } && !System.Text.RegularExpressions.Regex.IsMatch(request.Icon, "^\\['fas','[a-z0-9-]{1,80}'\\]$"))
            throw new ArgumentException("Application icon must be a selected Font Awesome solid icon.");

        var template = request.TemplateId is Guid id
            ? await db.Templates.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.RecordState == RecordState.Active, token)
                ?? throw new KeyNotFoundException("Template was not found.")
            : null;

        if (template is not null)
        {
            var existingApplication = await db.Applications.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.TenantId == request.TenantId && x.TemplateId == template.Id &&
                    (x.RecordState == RecordState.Active || x.RecordState == RecordState.Passive))
                .Select(x => new { x.Id, x.Name })
                .FirstOrDefaultAsync(token);
            if (existingApplication is not null)
                throw new TemplateAlreadyUsedException(template.Id, existingApplication.Id, existingApplication.Name);
        }

        // An application must be initialized from the immutable release it records,
        // not from the mutable template listing (which may have advanced later).
        var templateRelease = template is null ? null : await TemplateReleaseService.EnsureReleaseAsync(db, template, token);
        var manifest = templateRelease?.ManifestJson is { Length: > 0 }
            ? TemplateManifestService.Parse(templateRelease.ManifestJson) : null;

        var initialScreen = request.InitialScreen;
        if (initialScreen is not null &&
            (!System.Text.RegularExpressions.Regex.IsMatch(initialScreen.Key, "^[a-z][a-z0-9-]{0,79}$") ||
             string.IsNullOrWhiteSpace(initialScreen.Title) || initialScreen.Title.Length > 120 ||
             initialScreen.HtmlContent is null || initialScreen.HtmlContent.Length > 100_000))
            throw new ArgumentException("The initial screen needs a valid key, title, and HTML under 100 KB.");

        if (initialScreen is not null && manifest?.Screens.Count > 0 && initialScreen.Key != manifest.Screens[0].Key)
            throw new ArgumentException("The initial screen key must match the selected template's first screen.");

        var initialForm = request.InitialForm;

        if (initialForm is not null)
        {
            var keyPattern = "^[A-Za-z][A-Za-z0-9_-]*$";
            if (string.IsNullOrWhiteSpace(initialForm.ObjectName) || string.IsNullOrWhiteSpace(initialForm.FormName) ||
                !System.Text.RegularExpressions.Regex.IsMatch(initialForm.ObjectKey, keyPattern) ||
                !System.Text.RegularExpressions.Regex.IsMatch(initialForm.FormKey, keyPattern) ||
                initialForm.Fields is null || initialForm.Fields.Count > 100 ||
                initialForm.Fields.Any(field => field.Id is not null || string.IsNullOrWhiteSpace(field.Label) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(field.Key, keyPattern) || !Enum.IsDefined(field.Type)) ||
                initialForm.Fields.GroupBy(field => field.Key, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
                throw new ArgumentException("The initial form contains invalid names, keys, types, or too many fields.");

            if (initialForm.LayoutJson is not null) JsonDocument.Parse(initialForm.LayoutJson).Dispose();

            foreach (var field in initialForm.Fields)
                if (field.ConfigurationJson is not null) JsonDocument.Parse(field.ConfigurationJson).Dispose();
        }

        var entity = new BuilderApplication
        {
            TenantId = request.TenantId,
            Key = applicationKey,
            Name = request.Name.Trim(),
            Slugs = request.Slugs?.Select(slug => slug.Trim()).Where(slug => !string.IsNullOrWhiteSpace(slug)).ToArray() ?? Array.Empty<string>(),
            Icon = request.Icon,
            Description = request.Description?.Trim(),
            ApplicationType = request.ApplicationType,
            TemplateId = request.TemplateId,
            TemplateVersion = manifest?.Version,
            TemplateReleaseId = templateRelease?.Id,
            AppliedTemplateVersion = templateRelease?.ReleaseVersion,
            ThemeJson = request.ThemeJson is null ? templateRelease?.ThemeJson : TemplateThemeService.Validate(request.ThemeJson)
        };

        entity.VersionNo = request.VersionNo;
        entity.PublishedVersion = request.PublishedVersion;

        db.Applications.Add(entity);
        if (manifest is not null)
        {
            var objectIds = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            var formIds = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in manifest.Objects)
            {
                var obj = new BuilderObject { TenantId = request.TenantId, ApplicationId = entity.Id, Key = definition.Key, Name = definition.Name };
                objectIds.Add(definition.Key, obj.Id);
                entity.Objects.Add(obj);
            }
            foreach (var definition in manifest.Objects)
            {
                var obj = entity.Objects.Single(item => item.Key == definition.Key);
                foreach (var (field, index) in definition.Fields.Select((field, index) => (field, index)))
                    obj.Fields.Add(new BuilderField
                    {
                        TenantId = request.TenantId,
                        ObjectId = obj.Id,
                        Key = field.Key,
                        Label = field.Label,
                        Type = field.Type,
                        Required = field.Required,
                        Searchable = field.Searchable,
                        SortOrder = index,
                        ConfigurationJson = TemplateManifestService.ResolveFieldConfiguration(field.ConfigurationJson, objectIds)
                    });
                foreach (var form in definition.Forms)
                    obj.Forms.Add(new BuilderForm
                    {
                        TenantId = request.TenantId,
                        ObjectId = obj.Id,
                        Key = form.Key,
                        Name = form.Name,
                        LayoutJson = form.FormConfigJson
                    });
                foreach (var form in obj.Forms) formIds[$"{obj.Key}/{form.Key}"] = form.Id;
            }
            foreach (var relationship in manifest.Relationships ?? Array.Empty<TemplateRelationship>())
                db.Relationships.Add(new BuilderRelationship
                {
                    TenantId = request.TenantId,
                    SourceObjectId = objectIds[relationship.SourceObjectKey],
                    TargetObjectId = objectIds[relationship.TargetObjectKey],
                    Key = relationship.Key,
                    Name = relationship.Name,
                    Cardinality = RelationshipCardinalityRules.Normalize(relationship.Cardinality)
                });
            foreach (var (screen, index) in manifest.Screens.Select((screen, index) => (screen, index)))
            {
                entity.Screens.Add(new BuilderApplicationScreen
                {
                    TenantId = request.TenantId,
                    ApplicationId = entity.Id,
                    Key = screen.Key,
                    Title = index == 0 && initialScreen is not null ? initialScreen.Title.Trim() : screen.Title,
                    HtmlContent = index == 0 && initialScreen is not null ? initialScreen.HtmlContent : screen.HtmlContent,
                    ObjectId = objectIds[screen.ObjectKey],
                    FormKey = screen.FormKey,
                    DefinitionJson = screen.DefinitionJson is null ? null : TemplateManifestService.ClonePage(screen.DefinitionJson, manifest, objectIds, formIds)
                });
                if (manifest.Navigation is null)
                    entity.MenuItems.Add(new BuilderApplicationMenuItem
                    {
                        TenantId = request.TenantId,
                        ApplicationId = entity.Id,
                        Key = screen.Key,
                        Label = index == 0 && initialScreen is not null ? initialScreen.Title.Trim() : screen.Title,
                        Route = $"/builder/applications/{entity.Id}/screens/{screen.Key}",
                        Icon = screen.Icon,
                        SortOrder = index
                    });
            }
            if (manifest.Navigation is not null)
            {
                AddNavigation(manifest.Navigation, null);

                void AddNavigation(IReadOnlyList<TemplateNavigationItem> items, Guid? parentId)
                {
                    for (var index = 0; index < items.Count; index++)
                    {
                        var item = items[index];
                        var screen = item.ScreenKey is null
                            ? null
                            : manifest.Screens.SingleOrDefault(candidate => candidate.Key == item.ScreenKey);
                        var menuItem = new BuilderApplicationMenuItem
                        {
                            TenantId = request.TenantId,
                            ApplicationId = entity.Id,
                            ParentId = parentId,
                            Key = $"template-nav-{item.Key}",
                            Label = item.Label,
                            Route = screen is null ? null : $"/builder/applications/{entity.Id}/screens/{screen.Key}",
                            Icon = item.Icon,
                            SortOrder = index,
                            Visible = true
                        };
                        entity.MenuItems.Add(menuItem);
                        if (item.Children is { Count: > 0 }) AddNavigation(item.Children, menuItem.Id);
                    }
                }
            }
            foreach (var workflow in manifest.Workflows ?? Array.Empty<TemplateWorkflow>())
            {
                ValidateWorkflowDefinition(workflow.DefinitionJson, requireExecutable: false);
                db.Workflows.Add(new BuilderWorkflow
                {
                    TenantId = request.TenantId,
                    ApplicationId = entity.Id,
                    Key = workflow.Key,
                    Name = workflow.Name,
                    DefinitionJson = workflow.DefinitionJson,
                    Status = DefinitionStatus.Draft
                });
            }
        }
        if (initialScreen is not null && manifest?.Screens.Count is not > 0)
        {
            entity.Screens.Add(new BuilderApplicationScreen
            {
                TenantId = request.TenantId,
                ApplicationId = entity.Id,
                Key = initialScreen.Key,
                Title = initialScreen.Title.Trim(),
                HtmlContent = initialScreen.HtmlContent
            });
            entity.MenuItems.Add(new BuilderApplicationMenuItem
            {
                TenantId = request.TenantId,
                ApplicationId = entity.Id,
                Key = initialScreen.Key,
                Label = initialScreen.Title.Trim(),
                Route = $"/builder/applications/{entity.Id}/screens/{initialScreen.Key}",
                SortOrder = 0
            });
        }
        if (initialForm is not null)
        {
            var obj = entity.Objects.FirstOrDefault(item => string.Equals(item.Key, initialForm.ObjectKey, StringComparison.OrdinalIgnoreCase));
            if (obj is null)
            {
                obj = new BuilderObject { TenantId = request.TenantId, ApplicationId = entity.Id, Key = initialForm.ObjectKey.Trim(), Name = initialForm.ObjectName.Trim() };
                entity.Objects.Add(obj);
            }
            else obj.Name = initialForm.ObjectName.Trim();
            obj.Fields.Clear();
            foreach (var (field, index) in initialForm.Fields.Select((field, index) => (field, index)))
                obj.Fields.Add(new BuilderField
                {
                    TenantId = request.TenantId,
                    ObjectId = obj.Id,
                    Key = field.Key.Trim(),
                    Label = field.Label.Trim(),
                    Type = field.Type,
                    SortOrder = index,
                    Required = field.Required,
                    Searchable = field.Searchable,
                    ReadOnly = field.ReadOnly,
                    ConfigurationJson = field.ConfigurationJson
                });
            var form = obj.Forms.FirstOrDefault(item => string.Equals(item.Key, initialForm.FormKey, StringComparison.OrdinalIgnoreCase));
            if (form is null)
            {
                form = new BuilderForm { TenantId = request.TenantId, ObjectId = obj.Id, Key = initialForm.FormKey.Trim(), Name = initialForm.FormName.Trim(), LayoutJson = initialForm.LayoutJson };
                obj.Forms.Add(form);
            }
            else { form.Name = initialForm.FormName.Trim(); form.LayoutJson = initialForm.LayoutJson; }
            if (manifest?.Screens.Count is not > 0)
            {
                var firstScreen = entity.Screens.FirstOrDefault();
                if (firstScreen is not null) { firstScreen.ObjectId = obj.Id; firstScreen.FormKey = form.Key; }
            }
        }
        foreach (var screen in entity.Screens)
            screen.FormId = entity.Objects.SingleOrDefault(obj => obj.Id == screen.ObjectId)?.Forms.SingleOrDefault(form => form.Key == screen.FormKey)?.Id;

        var modules = request.Modules ?? Array.Empty<CreateInitialModuleRequest>();
        if (modules.Count > 50 || modules.Count == 0 && request.Modules is not null || modules.Any(module =>
            string.IsNullOrWhiteSpace(module.Key) || !System.Text.RegularExpressions.Regex.IsMatch(module.Key, "^[a-z][a-z0-9-]{0,79}$") ||
            string.IsNullOrWhiteSpace(module.Name) || module.Name.Length > 120 ||
            !entity.Screens.Any(screen => screen.Key == module.ScreenKey)) ||
            modules.GroupBy(module => module.Key, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            throw new ArgumentException("Define 1–50 modules with unique keys, names, and a valid application screen.");
        var usesTemplateNavigation = manifest?.Navigation is { Count: > 0 };
        if (modules.Count > 0 && !usesTemplateNavigation) entity.MenuItems.Clear();
        foreach (var (definition, index) in modules.Select((module, index) => (module, index)))
        {
            var screen = entity.Screens.Single(x => x.Key == definition.ScreenKey);
            var dataObject = entity.Objects.SingleOrDefault(x => x.Id == screen.ObjectId);
            var designedForm = dataObject?.Forms.SingleOrDefault(x => x.Key == screen.FormKey);
            var module = new BuilderApplicationModule
            {
                TenantId = request.TenantId,
                ApplicationId = entity.Id,
                Key = definition.Key.Trim(),
                Name = definition.Name.Trim(),
                Description = definition.Description?.Trim(),
                ScreenId = screen.Id,
                ObjectId = dataObject?.Id,
                FormId = designedForm?.Id
            };
            entity.Modules.Add(module);
            if (!usesTemplateNavigation)
            {
                entity.MenuItems.Add(new BuilderApplicationMenuItem
                {
                    TenantId = request.TenantId,
                    ApplicationId = entity.Id,
                    ModuleId = module.Id,
                    Key = definition.Key.Trim(),
                    Label = definition.Name.Trim(),
                    Icon = definition.Icon,
                    Route = $"/builder/applications/{entity.Id}/screens/{definition.ScreenKey}",
                    SortOrder = index,
                    Visible = definition.Visible
                });
            }
        }
        await db.SaveChangesAsync(token);
        return entity;
    }

    public async Task<BuilderObject> CreateObject(CreateObjectRequest request, CancellationToken token)
    {
        if (!await db.Applications.AnyAsync(x => x.Id == request.ApplicationId && x.TenantId == request.TenantId, token)) throw new KeyNotFoundException("Application was not found for this tenant.");
        var entity = new BuilderObject { TenantId = request.TenantId, ApplicationId = request.ApplicationId, Key = request.Key.Trim(), Name = request.Name.Trim() };
        db.Objects.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<BuilderField> CreateField(CreateFieldRequest request, CancellationToken token)
    {
        if (!await db.Objects.AnyAsync(x => x.Id == request.ObjectId && x.TenantId == request.TenantId, token)) throw new KeyNotFoundException("Object was not found for this tenant.");

        var entity = new BuilderField { TenantId = request.TenantId, ObjectId = request.ObjectId, Key = request.Key.Trim(), Label = request.Label.Trim(), Type = request.Type, SortOrder = request.SortOrder, Required = request.Required, Searchable = request.Searchable, ReadOnly = request.ReadOnly, ConfigurationJson = request.ConfigurationJson };

        db.Fields.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<BuilderForm> CreateForm(CreateFormRequest request, CancellationToken token)
    {
        if (!await db.Objects.AnyAsync(x => x.Id == request.ObjectId && x.TenantId == request.TenantId, token)) throw new KeyNotFoundException("Object was not found for this tenant.");

        var entity = new BuilderForm { TenantId = request.TenantId, ObjectId = request.ObjectId, Key = request.Key.Trim(), Name = request.Name.Trim(), LayoutJson = request.LayoutJson };

        db.Forms.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<BuilderRecord> CreateRecord(CreateRecordRequest request, CancellationToken token)
    {
        if (!await db.Objects.AnyAsync(x => x.Id == request.ObjectId && x.TenantId == request.TenantId && x.Status == DefinitionStatus.Published, token)) throw new InvalidOperationException("Only a published object can accept records.");

        ValidateRecordJson(request.DataJson);
        var entity = new BuilderRecord { TenantId = request.TenantId, ObjectId = request.ObjectId, DataJson = request.DataJson };
        db.Records.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<BuilderRecord?> GetRecord(Guid tenantId, Guid id, CancellationToken token) =>
        await db.Records.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, token);

    public async Task<BuilderRecord> UpdateRecord(Guid tenantId, Guid id, UpdateRecordRequest request, CancellationToken token)
    {
        var record = await db.Records.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, token) ?? throw new KeyNotFoundException("Record was not found.");
        if (record.Version != request.Version) throw new InvalidOperationException("The record was changed by another request.");
        ValidateRecordJson(request.DataJson); record.DataJson = request.DataJson; record.Version++; record.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token); return record;
    }

    public async Task<bool> ArchiveRecord(Guid tenantId, Guid id, CancellationToken token)
    {
        var record = await db.Records.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == tenantId, token);
        if (record is null) return false;
        db.Records.Remove(record); await db.SaveChangesAsync(token); return true;
    }

    private static void ValidateRecordJson(string dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson)) throw new ArgumentException("Record data is required.");
        using var document = JsonDocument.Parse(dataJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Record data must be a JSON object.");
    }

    public async Task<IReadOnlyList<string>> ValidateApplication(Guid tenantId, Guid applicationId, CancellationToken token)
    {
        var errors = new List<string>();
        var app = await db.Applications.Include(x => x.Objects).ThenInclude(x => x.Fields).SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);
        if (app is null) return ["Application was not found for this tenant."];
        if (string.IsNullOrWhiteSpace(app.Key)) errors.Add("Application key is required.");
        var objectKeyPattern = "^[A-Za-z][A-Za-z0-9_-]{0,79}$";
        var duplicateObjectKeys = app.Objects
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var obj in app.Objects)
        {
            if (string.IsNullOrWhiteSpace(obj.Name) || obj.Name.Length > 120)
                errors.Add($"Object '{obj.Key}' needs a name of 1–120 characters.");
            if (string.IsNullOrWhiteSpace(obj.Key) || !System.Text.RegularExpressions.Regex.IsMatch(obj.Key, objectKeyPattern))
                errors.Add($"Object '{obj.Name}' has an invalid key. Use a letter followed by up to 79 letters, numbers, underscores, or hyphens.");
            if (duplicateObjectKeys.Contains(obj.Key))
                errors.Add($"Object key '{obj.Key}' is duplicated. Object keys must be unique regardless of letter casing.");
            if (obj.Fields.Count == 0) errors.Add($"Object '{obj.Name}' must contain at least one field.");
            var duplicateFieldKeys = obj.Fields.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
            if (duplicateFieldKeys.Length > 0) errors.Add($"Object '{obj.Name}' contains duplicate field keys (keys are case-insensitive): {string.Join(", ", duplicateFieldKeys)}.");
            foreach (var field in obj.Fields)
            {
                if (string.IsNullOrWhiteSpace(field.Label) || field.Label.Length > 120)
                    errors.Add($"Field '{field.Key}' in object '{obj.Name}' needs a label of 1–120 characters.");
                if (string.IsNullOrWhiteSpace(field.Key) || !System.Text.RegularExpressions.Regex.IsMatch(field.Key, objectKeyPattern))
                    errors.Add($"Field '{field.Label}' in object '{obj.Name}' has an invalid key. Use a letter followed by up to 79 letters, numbers, underscores, or hyphens.");
            }
        }
        var modules = await db.ApplicationModules.Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var menus = await db.ApplicationMenuItems.Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var pages = await db.ApplicationScreens.Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var workflows = await db.Workflows.AsNoTracking().Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var dashboards = await db.Dashboards.AsNoTracking().Include(x => x.Widgets)
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var connectors = await db.Connectors.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.Enabled).ToListAsync(token);
        var webhookConnectorIds = connectors.Where(x => string.Equals(x.Type, "webhook", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Id).ToArray();
        var signedWebhookConnectorIds = webhookConnectorIds.Length == 0 ? new HashSet<Guid>() :
            (await db.ConnectorCredentials.AsNoTracking().Where(x => x.TenantId == tenantId &&
                    webhookConnectorIds.Contains(x.ConnectorId) && x.Active && x.Scheme == "hmac-sha256")
                .Select(x => x.ConnectorId).ToListAsync(token)).ToHashSet();
        var rules = await db.Rules.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var emailTemplates = await db.EmailTemplates.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var reports = await db.Reports.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var scheduledJobs = await db.ScheduledJobs.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var featureFlags = await db.FeatureFlags.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        var permissions = await db.Permissions.AsNoTracking().Include(x => x.Grants)
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId).ToListAsync(token);
        if (pages.Count == 0) errors.Add("Application must contain at least one page.");
        var duplicatePageKeys = pages.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            if (string.IsNullOrWhiteSpace(page.Key) || !System.Text.RegularExpressions.Regex.IsMatch(page.Key, "^[a-z][a-z0-9-]{0,79}$"))
                errors.Add($"Page '{page.Title}' has an invalid key. Use a lowercase letter followed by up to 79 lowercase letters, numbers, or hyphens.");
            if (duplicatePageKeys.Contains(page.Key))
                errors.Add($"Page key '{page.Key}' is duplicated. Page keys must be unique regardless of letter casing.");
            if (string.IsNullOrWhiteSpace(page.Title) || page.Title.Length > 120)
                errors.Add($"Page '{page.Key}' needs a title of 1–120 characters.");
            if (page.ObjectId is Guid pageObjectId && !app.Objects.Any(x => x.Id == pageObjectId))
                errors.Add($"Page '{page.Title}' is bound to a data object outside this application.");
            var hasRenderableContent = page.ObjectId is not null || !string.IsNullOrWhiteSpace(page.HtmlContent);
            if (page.DefinitionJson is not null)
            {
                try
                {
                    var definition = await new PageDefinitionService(db).Validate(tenantId, applicationId, page.DefinitionJson, token, publishing: true);
                    hasRenderableContent |= definition.Children.Count > 0;
                }
                catch (ArgumentException ex) { errors.Add($"Page '{page.Title}': {ex.Message}"); }
            }
            if (!hasRenderableContent)
                errors.Add($"Page '{page.Title}' is empty. Add page elements, bind a data object, or provide page content before publishing.");
            if (page.FormId is Guid formId && !await db.Forms.AnyAsync(x => x.Id == formId && x.TenantId == tenantId && x.ObjectId == page.ObjectId, token))
                errors.Add($"Page '{page.Title}' has an invalid form binding.");
        }
        foreach (var module in modules)
        {
            if (module.ScreenId is not null && !await db.ApplicationScreens.AnyAsync(x => x.Id == module.ScreenId && x.TenantId == tenantId && x.ApplicationId == applicationId, token))
                errors.Add($"Module '{module.Name}' needs an application screen.");
            if (module.ObjectId is Guid moduleObjectId && !app.Objects.Any(x => x.Id == moduleObjectId))
                errors.Add($"Module '{module.Name}' is bound to a data object outside this application.");
            if (module.FormId is Guid moduleFormId && (module.ObjectId is not Guid formObjectId ||
                !await db.Forms.AnyAsync(x => x.Id == moduleFormId && x.TenantId == tenantId && x.ObjectId == formObjectId, token)))
                errors.Add($"Module '{module.Name}' has a form that does not belong to its application data object.");
            // Modules are optional organisational groups; pages may contain no form or data source.
        }
        if (menus.Any(x => x.ModuleId != null && !modules.Any(m => m.Id == x.ModuleId))) errors.Add("A menu points to an invalid module.");
        if (menus.Any(x => x.ParentId is Guid parentId && !menus.Any(parent => parent.Id == parentId)))
            errors.Add("A menu item points to a parent outside this application.");
        var screenKeys = pages.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var menuRoutePrefix = $"/builder/applications/{applicationId}/screens/";
        foreach (var menu in menus.Where(x => !string.IsNullOrWhiteSpace(x.Route)))
        {
            var route = menu.Route!.Trim();
            if (!route.StartsWith(menuRoutePrefix, StringComparison.Ordinal))
            {
                errors.Add($"Menu '{menu.Label}' must route to a page in this application.");
                continue;
            }
            var targetScreenKey = route[menuRoutePrefix.Length..];
            if (string.IsNullOrWhiteSpace(targetScreenKey) || targetScreenKey.Contains('/') || targetScreenKey.Contains('?') ||
                targetScreenKey.Contains('#') || !screenKeys.Contains(targetScreenKey))
                errors.Add($"Menu '{menu.Label}' points to a page that does not exist in this application.");
        }
        var menuParents = menus.ToDictionary(x => x.Id, x => x.ParentId);
        var hasMenuCycle = menus.Any(item =>
        {
            var visited = new HashSet<Guid> { item.Id };
            var parentId = item.ParentId;
            while (parentId is Guid parent && menuParents.TryGetValue(parent, out var nextParent))
            {
                if (!visited.Add(parent)) return true;
                parentId = nextParent;
            }
            return false;
        });
        if (hasMenuCycle) errors.Add("Menu parent relationships cannot contain a cycle.");
        var permissionKeys = permissions.Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activePermissionUsers = (await db.ApplicationUsers.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.IsActive)
            .Select(x => x.Id).ToListAsync(token)).ToHashSet();
        var activePermissionGroups = (await db.UserGroups.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.IsActive)
            .Select(x => x.Id).ToListAsync(token)).ToHashSet();
        var activePermissionRoles = (await db.ApplicationRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.RecordState == RecordState.Active && x.IsActive)
            .Select(x => x.Key).ToListAsync(token)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var menu in menus.Where(x => !string.IsNullOrWhiteSpace(x.PermissionKey)))
            if (!permissionKeys.Contains(menu.PermissionKey!)) errors.Add($"Menu '{menu.Label}' refers to an undefined application permission '{menu.PermissionKey}'.");
        foreach (var permission in permissions)
        {
            if (permission.ObjectId is Guid permissionObjectId && !app.Objects.Any(x => x.Id == permissionObjectId))
                errors.Add($"Permission '{permission.Name}' is scoped to an object outside this application.");
            if (permission.RecordId is not null && permission.ObjectId is null)
                errors.Add($"Permission '{permission.Name}' has a record scope but no object scope.");
            foreach (var grant in permission.Grants)
            {
                var subjectExists = grant.SubjectType switch
                {
                    "user" => Guid.TryParse(grant.SubjectId, out var userId) && activePermissionUsers.Contains(userId),
                    "group" => Guid.TryParse(grant.SubjectId, out var groupId) && activePermissionGroups.Contains(groupId),
                    "role" => !string.IsNullOrWhiteSpace(grant.SubjectId) && activePermissionRoles.Contains(grant.SubjectId),
                    _ => false
                };
                if (!subjectExists)
                    errors.Add($"Permission '{permission.Name}' has an invalid, missing, or inactive {grant.SubjectType} grant subject.");
            }
        }
        var recordScopedPermissions = permissions.Where(x => x.RecordId is not null && x.ObjectId is not null).ToArray();
        if (recordScopedPermissions.Length > 0)
        {
            if (runtimeContextFactory is null)
                errors.Add("Record-scoped permissions cannot be published because the tenant runtime verifier is unavailable.");
            else
            {
                try
                {
                    await using var runtimeDb = await runtimeContextFactory.CreateForWorkerAsync(tenantId, token);
                    foreach (var permission in recordScopedPermissions)
                    {
                        if (!await runtimeDb.Records.AsNoTracking().AnyAsync(record => record.Id == permission.RecordId &&
                            record.TenantId == tenantId && record.ObjectId == permission.ObjectId, token))
                            errors.Add($"Permission '{permission.Name}' refers to a record that does not exist in its selected data object.");
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException or TimeoutException)
                {
                    errors.Add("Record-scoped permissions could not be verified against the tenant runtime database.");
                }
            }
        }
        foreach (var dashboard in dashboards)
        {
            if (string.IsNullOrWhiteSpace(dashboard.LayoutJson))
                errors.Add($"Dashboard '{dashboard.Name}' layout is required.");
            else if (dashboard.LayoutJson.Length > 100_000)
                errors.Add($"Dashboard '{dashboard.Name}' layout is larger than 100 KB.");
            else
            {
                try
                {
                    using var layout = JsonDocument.Parse(dashboard.LayoutJson);
                    if (layout.RootElement.ValueKind != JsonValueKind.Object)
                        errors.Add($"Dashboard '{dashboard.Name}' layout must be a JSON object.");
                }
                catch (JsonException) { errors.Add($"Dashboard '{dashboard.Name}' layout is not valid JSON."); }
            }
            foreach (var widget in dashboard.Widgets)
            {
                var widgetType = widget.Type.ToLowerInvariant();
                if (widgetType is not ("record-count" or "sum" or "average" or "min" or "max"))
                {
                    errors.Add($"Dashboard '{dashboard.Name}' contains unsupported widget type '{widget.Type}'.");
                    continue;
                }
                try
                {
                    if (string.IsNullOrWhiteSpace(widget.ConfigurationJson) || widget.ConfigurationJson.Length > 32_000)
                    {
                        errors.Add($"Dashboard '{dashboard.Name}' has a widget configuration larger than 32 KB.");
                        continue;
                    }
                    using var config = JsonDocument.Parse(widget.ConfigurationJson);
                    var root = config.RootElement;
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("objectId", out var objectNode) ||
                        objectNode.ValueKind != JsonValueKind.String || !Guid.TryParse(objectNode.GetString(), out var widgetObjectId) ||
                        !app.Objects.Any(x => x.Id == widgetObjectId))
                    {
                        errors.Add($"Dashboard '{dashboard.Name}' has a widget bound to an object outside this application.");
                        continue;
                    }
                    var objectFields = app.Objects.Single(x => x.Id == widgetObjectId).Fields;
                    var filters = DashboardWidgetFilters.Parse(root);
                    DashboardWidgetFilters.Validate(filters, objectFields);
                    if (widgetType != "record-count")
                    {
                        var fieldKey = root.TryGetProperty("field", out var fieldNode) && fieldNode.ValueKind == JsonValueKind.String
                            ? fieldNode.GetString() : null;
                        var field = app.Objects.Single(x => x.Id == widgetObjectId).Fields
                            .SingleOrDefault(x => string.Equals(x.Key, fieldKey, StringComparison.Ordinal));
                        if (field is null || field.Type is not (BuilderFieldType.Integer or BuilderFieldType.Decimal))
                            errors.Add($"Dashboard '{dashboard.Name}' has a metric widget with a missing or non-numeric field.");
                    }
                }
                catch (JsonException) { errors.Add($"Dashboard '{dashboard.Name}' contains a widget with invalid configuration JSON."); }
                catch (ArgumentException exception) { errors.Add($"Dashboard '{dashboard.Name}' widget '{widget.Key}': {exception.Message}"); }
            }
        }
        foreach (var connector in connectors)
        {
            try
            {
                ValidateConnectorInput(connector.Key, connector.Name, connector.Type, connector.ConfigurationJson);
                if (string.Equals(connector.Type, "webhook", StringComparison.OrdinalIgnoreCase))
                {
                    using var configuration = JsonDocument.Parse(connector.ConfigurationJson);
                    var objectId = Guid.Parse(configuration.RootElement.GetProperty("objectId").GetString()!);
                    if (!app.Objects.Any(obj => obj.Id == objectId && obj.RecordState == RecordState.Active))
                        errors.Add($"Integration '{connector.Name}' targets a data object that is not active in this application.");
                    if (!signedWebhookConnectorIds.Contains(connector.Id))
                        errors.Add($"Integration '{connector.Name}' requires an active HMAC-SHA256 signing credential before the application can be published.");
                }
            }
            catch (ArgumentException ex) { errors.Add($"Integration '{connector.Name}': {ex.Message}"); }
        }
        foreach (var rule in rules)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(rule.Key) || rule.Key.Length > 160 || string.IsNullOrWhiteSpace(rule.Name) || rule.Name.Length > 300)
                    throw new ArgumentException("Rule key and name are required and must be within supported limits.");
                RulesRuntimeService.ValidateDefinition(rule.DefinitionJson);
                await RuleDefinitionService.ValidateObjectFieldReferencesAsync(db, app, rule.DefinitionJson, token);
                await RuleDefinitionService.ValidateActionReferencesAsync(db, tenantId, app.Id, rule.DefinitionJson, token);
                using var ruleDefinition = JsonDocument.Parse(rule.DefinitionJson);
                if (ruleDefinition.RootElement.TryGetProperty("actions", out var ruleActions))
                {
                    foreach (var action in ruleActions.EnumerateArray().Where(action => action.ValueKind == JsonValueKind.Object &&
                        action.TryGetProperty("type", out var actionType) && actionType.ValueKind == JsonValueKind.String &&
                        string.Equals(actionType.GetString(), "workflow.start", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!action.TryGetProperty("workflowId", out var targetNode) || targetNode.ValueKind != JsonValueKind.String ||
                            !Guid.TryParse(targetNode.GetString(), out var targetWorkflowId) ||
                            workflows.All(x => x.Id != targetWorkflowId || x.Status != DefinitionStatus.Published))
                            throw new ArgumentException("A workflow.start action must reference a published workflow in this application.");
                    }
                }
            }
            catch (ArgumentException ex) { errors.Add($"Rule '{rule.Name}': {ex.Message}"); }
        }
        foreach (var emailTemplate in emailTemplates)
        {
            var emailError = SorteFederation.Builders.Endpoints.EmailTemplatesEndpoints.ValidateForPublishing(emailTemplate);
            if (emailError is not null) errors.Add($"Email template '{emailTemplate.Name}': {emailError}");
        }
        var duplicateFeatureFlagKeys = featureFlags.GroupBy(flag => flag.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
        foreach (var key in duplicateFeatureFlagKeys)
            errors.Add($"Feature flag key '{key}' is duplicated. Feature flag keys must be unique regardless of letter casing.");
        foreach (var featureFlag in featureFlags)
        {
            try { FeatureFlagService.ValidateDefinition(featureFlag.Key, featureFlag.RulesJson); }
            catch (ArgumentException exception) { errors.Add($"Feature flag '{featureFlag.Key}': {exception.Message}"); }
            catch (JsonException) { errors.Add($"Feature flag '{featureFlag.Key}' contains invalid rule JSON."); }
        }
        foreach (var report in reports)
        {
            if (string.IsNullOrWhiteSpace(report.Key) || report.Key.Length > 160 ||
                string.IsNullOrWhiteSpace(report.Name) || report.Name.Length > 300)
                errors.Add($"Report '{report.Name}' has an invalid key or name.");
            var reportObject = app.Objects.SingleOrDefault(x => x.Id == report.ObjectId);
            if (reportObject is null)
            {
                errors.Add($"Report '{report.Name}' is bound to a data object outside this application.");
                continue;
            }
            try
            {
                var reportDefinition = ReportDefinitionService.Parse(report.DefinitionJson);
                ReportDefinitionService.ValidateFields(reportDefinition, reportObject.Fields);
            }
            catch (ArgumentException exception) { errors.Add($"Report '{report.Name}': {exception.Message}"); }
        }
        var workflowStarts = new List<(string JobKey, Guid WorkflowId, Guid RecordId)>();
        foreach (var job in scheduledJobs)
        {
            if (string.IsNullOrWhiteSpace(job.Key) || job.Key.Length > 120)
                errors.Add($"Scheduled job '{job.Id}' has an invalid key.");
            if (!ScheduledJobTimeZones.TryGet(job.TimeZoneId, out _))
                errors.Add($"Scheduled job '{job.Key}' has an invalid time zone.");
            var scheduleType = (job.ScheduleType ?? string.Empty).Trim().ToLowerInvariant();
            if (scheduleType == "once")
            {
                if (job.RunAt is null) errors.Add($"Scheduled job '{job.Key}' requires a run time.");
            }
            else if (scheduleType == "recurring")
            {
                if (string.IsNullOrWhiteSpace(job.Schedule) || job.Schedule.Length > 200)
                    errors.Add($"Scheduled job '{job.Key}' has an invalid recurring schedule.");
                else
                {
                    try { _ = ScheduledJobRegistrationService.ToHangfireCron(job.Schedule); }
                    catch (ArgumentException) { errors.Add($"Scheduled job '{job.Key}' has an invalid recurring schedule."); }
                    catch (Cronos.CronFormatException) { errors.Add($"Scheduled job '{job.Key}' has an invalid recurring schedule."); }
                }
            }
            else errors.Add($"Scheduled job '{job.Key}' has an unsupported schedule type.");

            if (string.IsNullOrWhiteSpace(job.ActionJson) || System.Text.Encoding.UTF8.GetByteCount(job.ActionJson) > 100_000)
            {
                errors.Add($"Scheduled job '{job.Key}' has missing or oversized action details.");
                continue;
            }
            try
            {
                using var actionDocument = JsonDocument.Parse(job.ActionJson);
                var action = actionDocument.RootElement;
                if (action.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"Scheduled job '{job.Key}' action must be a JSON object.");
                    continue;
                }
                if (!ScheduledJobDefinitionValidator.IsSupportedAction(job.ActionType))
                {
                    errors.Add($"Scheduled job '{job.Key}' uses an unsupported action type.");
                    continue;
                }
                if (!ScheduledJobDefinitionValidator.IsValidAction(job.ActionType, action, out var actionError))
                {
                    errors.Add($"Scheduled job '{job.Key}': {actionError}");
                    continue;
                }

                string? ActionString(string property) => action.TryGetProperty(property, out var value) &&
                    value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (job.ActionType == "notification.create")
                {
                    var recipient = ActionString("recipientId");
                    if (!Guid.TryParse(recipient, out var recipientId) || !activePermissionUsers.Contains(recipientId))
                        errors.Add($"Scheduled job '{job.Key}' notification recipient is not an active tenant user.");
                }
                else if (job.ActionType == "workflow.start")
                {
                    if (Guid.TryParse(ActionString("workflowId"), out var workflowId) &&
                        Guid.TryParse(ActionString("recordId"), out var recordId))
                    {
                        if (workflows.All(x => x.Id != workflowId || x.Status == DefinitionStatus.Archived))
                            errors.Add($"Scheduled job '{job.Key}' references a workflow outside this application or one that is archived.");
                        workflowStarts.Add((job.Key, workflowId, recordId));
                    }
                }
                else if (job.ActionType == "report.generate")
                {
                    var reportKey = ActionString("reportKey");
                    var reportExists = reports.Any(x => string.IsNullOrWhiteSpace(reportKey) || x.Key == reportKey);
                    if (!reportExists) errors.Add($"Scheduled job '{job.Key}' does not reference a report in this application.");
                }
                else if (job.ActionType == "http.request")
                {
                    var uri = new Uri(ActionString("url")!, UriKind.Absolute);
                    var allowedHosts = scheduledApiOptions?.Value.AllowedHosts ?? [];
                    if (!allowedHosts.Any(host => string.Equals(host.Trim().TrimEnd('.'), uri.IdnHost.TrimEnd('.'), StringComparison.OrdinalIgnoreCase)))
                        errors.Add($"Scheduled job '{job.Key}' API host is not configured in ScheduledJobs:Api:AllowedHosts.");
                }
            }
            catch (JsonException) { errors.Add($"Scheduled job '{job.Key}' action is not valid JSON."); }
        }
        if (workflowStarts.Count > 0)
        {
            if (runtimeContextFactory is null)
                errors.Add("Scheduled workflow actions cannot be validated because the tenant runtime verifier is unavailable.");
            else
            {
                try
                {
                    await using var runtimeDb = await runtimeContextFactory.CreateForWorkerAsync(tenantId, token);
                    var recordIds = workflowStarts.Select(x => x.RecordId).Distinct().ToArray();
                    var records = await runtimeDb.Records.AsNoTracking().Where(x => x.TenantId == tenantId && recordIds.Contains(x.Id))
                        .Select(x => new { x.Id, x.ObjectId }).ToDictionaryAsync(x => x.Id, token);
                    foreach (var (jobKey, _, recordId) in workflowStarts)
                        if (!records.TryGetValue(recordId, out var record) || !app.Objects.Any(x => x.Id == record.ObjectId))
                            errors.Add($"Scheduled job '{jobKey}' references a record outside this application's data objects or a missing record.");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException or TimeoutException)
                {
                    errors.Add("Scheduled workflow records could not be verified against the tenant runtime database.");
                }
            }
        }
        foreach (var workflow in workflows)
        {
            if (workflow.Status == DefinitionStatus.Archived) continue;
            try
            {
                ValidateWorkflowDefinition(workflow.DefinitionJson, requireExecutable: true);
                await ValidateWorkflowTriggerObjectAsync(tenantId, applicationId, workflow.DefinitionJson, token);
                errors.AddRange(await ValidateWorkflowGraphBindingsAsync(tenantId, applicationId,
                    workflow.Name, workflow.DefinitionJson, token));
            }
            catch (ArgumentException ex) { errors.Add($"Workflow '{workflow.Name}': {ex.Message}"); }
            catch (JsonException ex) { errors.Add($"Workflow '{workflow.Name}': definition is not valid JSON ({ex.Message})"); }
        }
        return errors;
    }

    public async Task<object> PublishApplication(PublishApplicationRequest request, CancellationToken token, string? actorId = null)
    {
        var subdomain = request.Subdomain.Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(subdomain, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z") ||
            subdomain is "www" or "api" or "admin" or "mail" or "ftp")
            throw new InvalidOperationException("Choose a valid subdomain using letters, numbers, and hyphens.");

        // Serialize claims for a subdomain across Builder replicas. The lock is
        // transaction-scoped, so both publish entry points must keep this call
        // inside their existing retryable database transaction.
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Application publishing requires an active database transaction.");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({subdomain}, 0))", token);

        var errors = await ValidateApplication(request.TenantId, request.ApplicationId, token);

        if (errors.Count != 0) throw new InvalidOperationException(string.Join(" ", errors));

        var app = await db.Applications.SingleAsync(x => x.Id == request.ApplicationId && x.TenantId == request.TenantId, token);
        var otherPublishedSlugs = await db.Applications.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id != app.Id && x.Status == DefinitionStatus.Published && x.RecordState != RecordState.Deleted && x.Slugs != null)
            .Select(x => x.Slugs!).ToListAsync(token);
        if (otherPublishedSlugs.Any(slugs => slugs.Contains(subdomain, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidOperationException("That subdomain is already in use. Choose another one.");
        app.Slugs = [subdomain];

        // New applications start at their declared version. Increment only after
        // at least one immutable published snapshot already exists.
        var hasPublishedVersion = await db.ApplicationVersions.AnyAsync(x =>
            x.TenantId == request.TenantId && x.ApplicationId == app.Id && x.State == GovernanceState.Published, token);
        if (hasPublishedVersion || (app.PublishedVersion is not null &&
            System.Text.RegularExpressions.Regex.IsMatch(app.PublishedVersion, @"\A[0-9]+\z")))
            app.PublishedVersion = IncrementPatchVersion(app.PublishedVersion);
        app.Status = DefinitionStatus.Published;
        app.Version++;
        app.UpdatedAt = DateTimeOffset.UtcNow;

        var objects = await db.Objects.Include(x => x.Fields).Where(x => x.TenantId == request.TenantId && x.ApplicationId == app.Id).ToListAsync(token);

        foreach (var obj in objects) { obj.Status = DefinitionStatus.Published; obj.Version++; obj.UpdatedAt = DateTimeOffset.UtcNow; }

        var objectIds = objects.Select(x => x.Id).ToArray();
        var forms = await db.Forms.Where(x => x.TenantId == request.TenantId && objectIds.Contains(x.ObjectId)).ToListAsync(token);

        foreach (var form in forms) { form.Status = DefinitionStatus.Published; form.Version++; form.UpdatedAt = DateTimeOffset.UtcNow; }
        var modules = await db.ApplicationModules.Where(x => x.TenantId == request.TenantId && x.ApplicationId == app.Id).ToListAsync(token);
        foreach (var module in modules) { module.Status = DefinitionStatus.Published; module.Version++; module.UpdatedAt = DateTimeOffset.UtcNow; }
        var workflows = await db.Workflows.Where(x => x.TenantId == request.TenantId && x.ApplicationId == app.Id).ToListAsync(token);
        foreach (var workflow in workflows.Where(x => x.Status == DefinitionStatus.Draft))
        {
            workflow.Status = DefinitionStatus.Published;
            workflow.Version++;
            workflow.UpdatedAt = DateTimeOffset.UtcNow;
        }
        var menus = await db.ApplicationMenuItems.AsNoTracking().Where(x => x.TenantId == request.TenantId && x.ApplicationId == app.Id).OrderBy(x => x.SortOrder).ToListAsync(token);
        var screens = await db.ApplicationScreens.AsNoTracking().Where(x => x.TenantId == request.TenantId && x.ApplicationId == app.Id).ToListAsync(token);
        var sourceTemplate = app.TemplateId is Guid templateId
            ? await db.Templates.AsNoTracking().Where(x => x.Id == templateId)
                .Select(x => new { x.Id, x.Key, x.Name, x.Category, x.IsBuiltIn }).SingleOrDefaultAsync(token)
            : null;

        var snapshot = JsonSerializer.Serialize(new
        {
            app.Id,
            app.Key,
            app.Name,
            app.PublishedVersion,
            app.ThemeJson,
            app.VersionNo,
            TemplateSource = sourceTemplate is null && app.TemplateId is null ? null : new
            {
                TemplateId = app.TemplateId,
                TemplateKey = sourceTemplate?.Key,
                TemplateName = sourceTemplate?.Name,
                Category = sourceTemplate?.Category,
                IsBuiltIn = sourceTemplate?.IsBuiltIn,
                SourceKind = sourceTemplate is null ? "Unknown" : sourceTemplate.IsBuiltIn ? "Prebuilt" : "DesignStudio",
                ReleaseId = app.TemplateReleaseId,
                ReleaseVersion = app.AppliedTemplateVersion,
                ManifestVersion = app.TemplateVersion
            },
            Modules = modules.Select(m => new { m.Id, m.Key, m.Name, m.Description, m.ScreenId, m.ObjectId, m.FormId }),
            Menus = menus.Select(m => new { m.Id, m.ParentId, m.ModuleId, m.Key, m.Label, m.Route, m.Icon, m.SortOrder, m.Visible, m.PermissionKey }),
            Screens = screens.Select(s => new { s.Id, s.Key, s.Title, s.HtmlContent, s.ObjectId, s.FormKey, s.FormId, s.DefinitionJson }),
            Workflows = workflows.Where(w => w.Status == DefinitionStatus.Published)
                .Select(w => new { w.Id, w.Key, w.Name, w.Version, w.DefinitionJson }),
            Forms = forms.Select(f => new { f.Id, f.ObjectId, f.Key, f.Name, f.LayoutJson }),
            Objects = objects.Select(o => new { o.Id, o.Key, o.Name, Fields = o.Fields.Select(f => new { f.Id, f.Key, f.Label, f.Type, f.Required, f.Searchable, f.ReadOnly, f.SortOrder, f.ConfigurationJson }) })
        }, new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });

        db.ApplicationVersions.Add(new BuilderApplicationVersion
        {
            TenantId = request.TenantId,
            ApplicationId = app.Id,
            VersionNumber = app.PublishedVersion,
            State = GovernanceState.Published,
            SnapshotJson = snapshot,
            PublishedAt = DateTimeOffset.UtcNow
        });
        db.AuditEvents.Add(new BuilderAuditEvent
        {
            TenantId = request.TenantId,
            EventType = "ApplicationPublished",
            ResourceType = "BuilderApplication",
            ResourceId = app.Id,
            ActorId = actorId,
            DataJson = JsonSerializer.Serialize(new { app.PublishedVersion, HostingTarget = "Sorte", OperationalState = app.RecordState.ToString() })
        });

        await db.SaveChangesAsync(token);
        var startScreenKey = menus.Where(menu => menu.Visible && menu.Route == $"/builder/applications/{app.Id}/screens/{menu.Key}" &&
                screens.Any(screen => screen.Key == menu.Key))
            .OrderByDescending(menu => menu.Key.ToLower() == "dashboard")
            .ThenBy(menu => menu.SortOrder).ThenBy(menu => menu.Key).Select(menu => menu.Key).FirstOrDefault()
            ?? screens.OrderBy(screen => screen.Key.ToLower() == "dashboard" ? 0 : 1)
                .ThenBy(screen => screen.CreatedAt).Select(screen => screen.Key).FirstOrDefault();
        return new { app.Id, app.PublishedVersion, app.Status, Subdomain = subdomain, StartScreenKey = startScreenKey };
    }

    public async Task<BuilderApplicationVersion> ApproveVersion(ApproveApplicationVersionRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var version = await db.ApplicationVersions.SingleOrDefaultAsync(x => x.Id == request.VersionId && x.TenantId == request.TenantId, token) ?? throw new KeyNotFoundException("Application version was not found.");

        version.State = request.Approve ? GovernanceState.Approved : GovernanceState.Rejected;
        version.ValidationErrorsJson = request.Approve ? null : JsonSerializer.Serialize(new[] { request.Reason ?? "Rejected by approver." });
        version.ApprovedBy = user.Identity?.Name;
        version.ApprovedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);

        return version;
    }

    public async Task<BuilderRelationship> CreateRelationship(CreateRelationshipRequest request, CancellationToken token)
    {
        var objects = await db.Objects.AsNoTracking()
            .Where(x => x.TenantId == request.TenantId && (x.Id == request.SourceObjectId || x.Id == request.TargetObjectId))
            .Select(x => new { x.Id, x.ApplicationId }).ToListAsync(token);

        var source = objects.SingleOrDefault(x => x.Id == request.SourceObjectId);

        var target = objects.SingleOrDefault(x => x.Id == request.TargetObjectId);

        if (source is null || target is null) throw new KeyNotFoundException("Both relationship objects must belong to the tenant.");

        if (source.ApplicationId != target.ApplicationId) throw new ArgumentException("Relationship objects must belong to the same application.");

        if (string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Relationship key and name are required.");

        var cardinality = RelationshipCardinalityRules.Normalize(request.Cardinality);

        var entity = new BuilderRelationship { TenantId = request.TenantId, SourceObjectId = request.SourceObjectId, TargetObjectId = request.TargetObjectId, Key = request.Key.Trim(), Name = request.Name.Trim(), Cardinality = cardinality };

        db.Relationships.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<IReadOnlyList<BuilderRelationship>> ListRelationships(Guid tenantId, Guid applicationId, CancellationToken token)
    {
        if (!await db.Applications.AsNoTracking().AnyAsync(x => x.Id == applicationId && x.TenantId == tenantId, token))
            throw new KeyNotFoundException("Application was not found for this tenant.");
        var objectIds = db.Objects.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId)
            .Select(x => x.Id);
        return await db.Relationships.AsNoTracking()
            .Where(x => x.TenantId == tenantId && objectIds.Contains(x.SourceObjectId) && objectIds.Contains(x.TargetObjectId))
            .OrderBy(x => x.Name).ToListAsync(token);
    }

    public async Task<BuilderPermission> CreatePermission(CreatePermissionRequest request, CancellationToken token)
    {
        if (!await db.Applications.AnyAsync(x => x.Id == request.ApplicationId && x.TenantId == request.TenantId, token)) throw new KeyNotFoundException("Application was not found for this tenant.");
        if (string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.ResourceType) || string.IsNullOrWhiteSpace(request.Action)) throw new ArgumentException("Permission key, resource type, and action are required.");
        var entity = new BuilderPermission { TenantId = request.TenantId, ApplicationId = request.ApplicationId, Key = request.Key.Trim(), Name = request.Name.Trim(), ResourceType = request.ResourceType.Trim(), Action = request.Action.Trim() };

        db.Permissions.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<BuilderPermissionGrant> GrantPermission(GrantPermissionRequest request, CancellationToken token)
    {
        var permission = await db.Permissions.SingleOrDefaultAsync(x => x.Id == request.PermissionId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Permission was not found for this tenant.");

        var subjectType = request.SubjectType.Trim().ToLowerInvariant();

        if (subjectType is not ("user" or "role")) throw new ArgumentException("SubjectType must be user or role.");

        if (string.IsNullOrWhiteSpace(request.SubjectId)) throw new ArgumentException("SubjectId is required.");

        var existing = await db.PermissionGrants.SingleOrDefaultAsync(x => x.TenantId == request.TenantId && x.PermissionId == permission.Id && x.SubjectType == subjectType && x.SubjectId == request.SubjectId.Trim(), token);

        if (existing is not null) return existing;
        var grant = new BuilderPermissionGrant { TenantId = request.TenantId, PermissionId = permission.Id, SubjectType = subjectType, SubjectId = request.SubjectId.Trim() };

        db.PermissionGrants.Add(grant);
        await db.SaveChangesAsync(token); return grant;
    }

    public async Task<bool> RevokePermission(Guid tenantId, Guid grantId, CancellationToken token)
    {
        var grant = await db.PermissionGrants.SingleOrDefaultAsync(x => x.Id == grantId && x.TenantId == tenantId, token);
        if (grant is null) return false;
        db.PermissionGrants.Remove(grant);
        await db.SaveChangesAsync(token);
        return true;
    }

    public async Task<BuilderWorkflow> CreateWorkflow(CreateWorkflowRequest request, CancellationToken token)
    {
        if (!await db.Applications.AnyAsync(x => x.Id == request.ApplicationId && x.TenantId == request.TenantId, token)) throw new KeyNotFoundException("Application was not found for this tenant.");

        if (string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Workflow key and name are required.");
        var key = request.Key.Trim().ToLowerInvariant();

        if (!System.Text.RegularExpressions.Regex.IsMatch(key, @"\A[a-z][a-z0-9-]{0,79}\z")) throw new ArgumentException("Workflow key must be a lowercase slug.");

        if (await db.Workflows.AnyAsync(x => x.TenantId == request.TenantId && x.ApplicationId == request.ApplicationId && x.Key == key, token)) throw new InvalidOperationException("A workflow with this key already exists in the application.");

        ValidateWorkflowDefinition(request.DefinitionJson, requireExecutable: false);
        var entity = new BuilderWorkflow { TenantId = request.TenantId, ApplicationId = request.ApplicationId, Key = key, Name = request.Name.Trim(), DefinitionJson = request.DefinitionJson };

        db.Workflows.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public Task<List<BuilderWorkflow>> ListWorkflows(Guid tenantId, Guid applicationId, CancellationToken token) =>
        db.Workflows.AsNoTracking().Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId)
            .OrderByDescending(x => x.UpdatedAt).ToListAsync(token);

    public async Task<BuilderWorkflow> UpdateWorkflow(Guid tenantId, Guid workflowId, UpdateWorkflowRequest request, CancellationToken token)
    {
        if (request.TenantId != tenantId) throw new UnauthorizedAccessException("Tenant mismatch.");

        var workflow = await db.Workflows.SingleOrDefaultAsync(x => x.Id == workflowId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Workflow was not found.");

        if (workflow.Status != DefinitionStatus.Draft) throw new InvalidOperationException("Only draft workflows can be edited.");
        if (string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Workflow name is required.");

        ValidateWorkflowDefinition(request.DefinitionJson, requireExecutable: false);

        workflow.Name = request.Name.Trim();

        workflow.DefinitionJson = request.DefinitionJson;

        workflow.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return workflow;
    }

    public async Task<IReadOnlyList<ConnectorSummary>> ListConnectors(Guid applicationId, Guid tenantId,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");

        if (!ApplicationEditingPolicy.CanView(user, app)) throw new UnauthorizedAccessException("You cannot view integrations for this application.");
        var connectors = await db.Connectors.AsNoTracking().Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId)
            .OrderBy(x => x.Name).ToListAsync(token);

        var ids = connectors.Select(x => x.Id).ToArray();

        var credentials = await db.ConnectorCredentials.AsNoTracking().Where(x => x.TenantId == tenantId && ids.Contains(x.ConnectorId))
            .Select(x => new { x.Id, x.ConnectorId, x.Scheme, x.Active, x.CreatedAt }).ToListAsync(token);

        return connectors.Select(connector => new ConnectorSummary(connector.Id, connector.TenantId,
            connector.ApplicationId, connector.Key, connector.Name, connector.Type, SafeConnectorConfigurationJson(connector.ConfigurationJson),
            connector.Enabled, credentials.Where(x => x.ConnectorId == connector.Id)
                .Select(x => new ConnectorCredentialSummary(x.Id, x.Scheme, x.Active, x.CreatedAt)).ToArray())).ToArray();

    }

    public async Task<BuilderConnector> CreateConnector(CreateConnectorRequest request,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var app = await db.Applications.SingleOrDefaultAsync(x => x.Id == request.ApplicationId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this tenant.");

        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot configure integrations for this application.");
        ValidateConnectorInput(request.Key, request.Name, request.Type, request.ConfigurationJson);

        await ValidateWebhookObjectBinding(request.TenantId, request.ApplicationId, request.Type, request.ConfigurationJson, token);
        var key = request.Key.Trim();

        if (await db.Connectors.AnyAsync(x => x.TenantId == request.TenantId && x.ApplicationId == request.ApplicationId && x.Key == key, token))
            throw new InvalidOperationException("An integration with this key already exists in the application.");

        var connector = new BuilderConnector { TenantId = request.TenantId, ApplicationId = request.ApplicationId,
            Key = key, Name = request.Name.Trim(), Type = request.Type.Trim().ToLowerInvariant(), ConfigurationJson = request.ConfigurationJson };

        db.Connectors.Add(connector); await db.SaveChangesAsync(token); return connector;

    }

    public async Task<BuilderConnector> UpdateConnector(Guid connectorId, UpdateConnectorRequest request,
        System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        var connector = await db.Connectors.SingleOrDefaultAsync(x => x.Id == connectorId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Integration was not found.");

        var app = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == connector.ApplicationId && x.TenantId == request.TenantId, token)
            ?? throw new KeyNotFoundException("Application was not found for this integration.");

        if (!ApplicationEditingPolicy.CanEdit(user, app)) throw new UnauthorizedAccessException("You cannot configure integrations for this application.");
        ValidateConnectorInput(request.Key, request.Name, connector.Type, request.ConfigurationJson);

        await ValidateWebhookObjectBinding(request.TenantId, connector.ApplicationId, connector.Type, request.ConfigurationJson, token);
        var key = request.Key.Trim();

        if (await db.Connectors.AnyAsync(x => x.TenantId == request.TenantId && x.ApplicationId == connector.ApplicationId && x.Id != connectorId && x.Key == key, token))
            throw new InvalidOperationException("An integration with this key already exists in the application.");

        connector.Key = key; connector.Name = request.Name.Trim(); connector.ConfigurationJson = request.ConfigurationJson;

        connector.Enabled = request.Enabled; connector.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(token); return connector;
    }

    private static void ValidateConnectorInput(string key, string name, string type, string configurationJson)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Trim().Length > 160 || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 300)
            throw new ArgumentException("Integration key and name are required and must be within supported limits.");

        var normalizedType = type.Trim().ToLowerInvariant();

        if (normalizedType == "webhook")
        {
            if (string.IsNullOrWhiteSpace(configurationJson) || configurationJson.Length > 32_000)
                throw new ArgumentException("Webhook configuration is required and must be no larger than 32 KB.");
            try
            {
                using var configuration = JsonDocument.Parse(configurationJson);
                var root = configuration.RootElement;

                if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Any(property => property.Name != "objectId") ||
                    !root.TryGetProperty("objectId", out var objectIdNode) || objectIdNode.ValueKind != JsonValueKind.String ||
                    !Guid.TryParse(objectIdNode.GetString(), out _))
                    throw new ArgumentException("Webhook configuration requires only a valid objectId.");

            }
            catch (JsonException ex) { throw new ArgumentException("Webhook configuration must be valid JSON.", ex); }
            return;
        }

        if (normalizedType is not ("http" or "rest"))
            throw new ArgumentException("Only HTTP, REST, and inbound webhook connector types are supported by this runtime.");

        if (string.IsNullOrWhiteSpace(configurationJson) || configurationJson.Length > 32_000)
            throw new ArgumentException("Integration configuration is required and must be no larger than 32 KB.");

        try
        {
            using var configuration = JsonDocument.Parse(configurationJson);

            var root = configuration.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Any(property => property.Name is not ("url" or "method" or "timeoutSeconds")))
                throw new ArgumentException("Connector configuration may contain only url, method, and timeoutSeconds fields.");

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("url", out var urlNode) ||
                urlNode.ValueKind != JsonValueKind.String || !Uri.TryCreate(urlNode.GetString(), UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new ArgumentException("Integration configuration requires an absolute HTTPS url.");

            if (root.TryGetProperty("method", out var methodNode) && (methodNode.ValueKind != JsonValueKind.String ||
                methodNode.GetString()?.ToUpperInvariant() is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD")))
                throw new ArgumentException("Integration HTTP method is not supported.");

            if (root.TryGetProperty("timeoutSeconds", out var timeoutNode) &&
                (timeoutNode.ValueKind != JsonValueKind.Number || !timeoutNode.TryGetInt32(out var timeoutSeconds) || timeoutSeconds is < 1 or > 120))
                throw new ArgumentException("Integration timeoutSeconds must be between 1 and 120.");

        }
        catch (JsonException ex) { throw new ArgumentException("Integration configuration must be valid JSON.", ex); }
    }

    private async Task ValidateWebhookObjectBinding(Guid tenantId, Guid applicationId, string type,
        string configurationJson, CancellationToken token)
    {
        if (!string.Equals(type, "webhook", StringComparison.OrdinalIgnoreCase)) return;
        using var configuration = JsonDocument.Parse(configurationJson);
        var objectId = Guid.Parse(configuration.RootElement.GetProperty("objectId").GetString()!);
        if (!await db.Objects.AnyAsync(x => x.Id == objectId && x.TenantId == tenantId &&
            x.ApplicationId == applicationId && x.RecordState == RecordState.Active, token))
            throw new ArgumentException("Webhook target data object must be active and belong to this application.");
    }

    private static string SafeConnectorConfigurationJson(string configurationJson)
    {
        try
        {
            using var configuration = JsonDocument.Parse(configurationJson);
            var root = configuration.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("objectId", out var objectIdNode) &&
                objectIdNode.ValueKind == JsonValueKind.String && Guid.TryParse(objectIdNode.GetString(), out var objectId) &&
                root.EnumerateObject().All(property => property.Name == "objectId"))
                return JsonSerializer.Serialize(new { objectId });
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("url", out var urlNode) || urlNode.ValueKind != JsonValueKind.String ||
                !Uri.TryCreate(urlNode.GetString(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return "{}";
            var method = root.TryGetProperty("method", out var methodNode) && methodNode.ValueKind == JsonValueKind.String
                ? methodNode.GetString()?.ToUpperInvariant() : "POST";
            if (method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD")) return "{}";
            var timeoutSeconds = root.TryGetProperty("timeoutSeconds", out var timeoutNode) &&
                timeoutNode.ValueKind == JsonValueKind.Number && timeoutNode.TryGetInt32(out var configuredTimeout) && configuredTimeout is >= 1 and <= 120
                    ? configuredTimeout : 30;
            return JsonSerializer.Serialize(new { url = uri.AbsoluteUri, method, timeoutSeconds });
        }
        catch (JsonException) { return "{}"; }
    }

    public async Task<bool> HasPermission(Guid tenantId, Guid applicationId, string resourceType, string action, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        if (BuilderRoleNames.IsSystemAdmin(user)) return true;
        if (user.HasClaim("builder_user", "true") &&
            (!Guid.TryParse(user.FindFirstValue("tenant_id"), out var tokenTenantId) || tokenTenantId != tenantId ||
             !Guid.TryParse(user.FindFirstValue("builder_application_id"), out var tokenApplicationId) || tokenApplicationId != applicationId))
            return false;
        if (user.IsInRole(BuilderRoleNames.TenantAdmin) && user.Claims.Any(x => x.Type == "tenant_id" && x.Value == tenantId.ToString())) return true;
        var permissionIds = await db.Permissions.Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.ResourceType == resourceType && x.Action == action).Select(x => x.Id).ToListAsync(token);
        if (permissionIds.Count == 0) return false;
        var permissionKey = $"{resourceType}:{action}";
        if (user.Claims.Any(x => (x.Type is "builder_permission" or "permission") && (x.Value == permissionKey || x.Value == "*"))) return true;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub") ?? user.FindFirstValue("user_id");
        var roles = user.FindAll("builder_app_role").Concat(user.FindAll(ClaimTypes.Role))
            .Concat(user.FindAll("role")).Select(x => x.Value).Distinct().ToArray();
        return await db.PermissionGrants.AnyAsync(x => x.TenantId == tenantId && permissionIds.Contains(x.PermissionId) && ((x.SubjectType == "user" && userId != null && x.SubjectId == userId) || (x.SubjectType == "role" && roles.Contains(x.SubjectId))), token);
    }

    public Task<List<BuilderRecord>> QueryRecords(Guid tenantId, Guid objectId, string? search, CancellationToken token)
    {
        var query = db.Records.AsNoTracking().Where(x => x.TenantId == tenantId && x.ObjectId == objectId);

        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.DataJson.Contains(search));

        return query.OrderByDescending(x => x.UpdatedAt).Take(500).ToListAsync(token);
    }

    public async Task<BuilderRecordRelationship> CreateRecordRelationship(CreateRecordRelationshipRequest request, CancellationToken token)
    {
        var relation = await db.Relationships.SingleOrDefaultAsync(x => x.Id == request.RelationshipId && x.TenantId == request.TenantId, token) ?? throw new KeyNotFoundException("Relationship was not found.");
        var source = await db.Records.AnyAsync(x => x.Id == request.SourceRecordId && x.TenantId == request.TenantId && x.ObjectId == relation.SourceObjectId, token);
        var target = await db.Records.AnyAsync(x => x.Id == request.TargetRecordId && x.TenantId == request.TenantId && x.ObjectId == relation.TargetObjectId, token);
        if (!source || !target) throw new InvalidOperationException("Records do not match the relationship objects.");
        var entity = new BuilderRecordRelationship { TenantId = request.TenantId, RelationshipId = request.RelationshipId, SourceRecordId = request.SourceRecordId, TargetRecordId = request.TargetRecordId };
        db.RecordRelationships.Add(entity); await db.SaveChangesAsync(token); return entity;
    }

    public async Task<BuilderWorkflowInstance> StartWorkflow(StartWorkflowRequest request, CancellationToken token)
    {
        if (!await db.Workflows.AnyAsync(x => x.Id == request.WorkflowId && x.TenantId == request.TenantId && x.Status == DefinitionStatus.Published, token)) throw new InvalidOperationException("Only a published workflow can be started.");
        if (!await db.Records.AnyAsync(x => x.Id == request.RecordId && x.TenantId == request.TenantId, token)) throw new KeyNotFoundException("Record was not found.");
        var instance = new BuilderWorkflowInstance { TenantId = request.TenantId, WorkflowId = request.WorkflowId, RecordId = request.RecordId };
        db.WorkflowInstances.Add(instance);
        instance.Tasks.Add(new BuilderWorkflowTask { TenantId = request.TenantId, Name = "Initial task" });
        await db.SaveChangesAsync(token); return instance;
    }

    public async Task<BuilderWorkflow> PublishWorkflow(Guid tenantId, Guid workflowId, CancellationToken token)
    {
        var workflow = await db.Workflows.SingleOrDefaultAsync(x => x.Id == workflowId && x.TenantId == tenantId, token) ?? throw new KeyNotFoundException("Workflow was not found.");
        if (workflow.Status != DefinitionStatus.Draft) throw new InvalidOperationException("Only draft workflows can be published. Reactivate archived workflows instead.");
        ValidateWorkflowDefinition(workflow.DefinitionJson, requireExecutable: true);
        await ValidateWorkflowTriggerObjectAsync(tenantId, workflow.ApplicationId, workflow.DefinitionJson, token);
        var bindingErrors = await ValidateWorkflowGraphBindingsAsync(tenantId, workflow.ApplicationId,
            workflow.Name, workflow.DefinitionJson, token);
        if (bindingErrors.Count > 0) throw new ArgumentException(string.Join(" ", bindingErrors));
        workflow.Status = DefinitionStatus.Published; workflow.Version++; workflow.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token); return workflow;
    }

    public async Task<BuilderWorkflow> DeactivateWorkflow(Guid tenantId, Guid workflowId, CancellationToken token)
    {
        var workflow = await db.Workflows.SingleOrDefaultAsync(x => x.Id == workflowId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Workflow was not found.");
        if (workflow.Status != DefinitionStatus.Published) throw new InvalidOperationException("Only active workflows can be deactivated.");
        workflow.Status = DefinitionStatus.Archived;
        workflow.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return workflow;
    }

    public async Task<BuilderWorkflow> ReactivateWorkflow(Guid tenantId, Guid workflowId, CancellationToken token)
    {
        var workflow = await db.Workflows.SingleOrDefaultAsync(x => x.Id == workflowId && x.TenantId == tenantId, token)
            ?? throw new KeyNotFoundException("Workflow was not found.");
        if (workflow.Status != DefinitionStatus.Archived) throw new InvalidOperationException("Only deactivated workflows can be reactivated.");
        ValidateWorkflowDefinition(workflow.DefinitionJson, requireExecutable: true);
        await ValidateWorkflowTriggerObjectAsync(tenantId, workflow.ApplicationId, workflow.DefinitionJson, token);
        var bindingErrors = await ValidateWorkflowGraphBindingsAsync(tenantId, workflow.ApplicationId,
            workflow.Name, workflow.DefinitionJson, token);
        if (bindingErrors.Count > 0) throw new ArgumentException(string.Join(" ", bindingErrors));
        workflow.Status = DefinitionStatus.Published;
        workflow.Version++;
        workflow.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return workflow;
    }

    private static void ValidateWorkflowDefinition(string definitionJson, bool requireExecutable = true)
    {
        using var document = JsonDocument.Parse(definitionJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Workflow definition must be a JSON object.");
        if (root.TryGetProperty("purchaseApproval", out _) && !PurchaseApprovalDefinition.TryParse(definitionJson, out _))
            throw new ArgumentException("Purchase approval workflow configuration is invalid. Check its request fields and approval tasks.");
        if (requireExecutable && root.TryGetProperty("designOnly", out var designOnly) && designOnly.ValueKind == JsonValueKind.True)
            throw new ArgumentException("Design-only workflow templates cannot be published or executed.");
        if (WorkflowGraphInterpreter.HasGraph(definitionJson))
        {
            if (requireExecutable) _ = WorkflowGraphInterpreter.Parse(definitionJson);
            else if (!root.TryGetProperty("connections", out var connections) || connections.ValueKind != JsonValueKind.Array)
                throw new ArgumentException("Workflow graph connections must be an array.");
            return;
        }
        if (!root.TryGetProperty("tasks", out var tasks))
        {
            if (requireExecutable)
                throw new ArgumentException("A published workflow must define an executable graph or at least one task.");
            return;
        }
        if (tasks.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Workflow tasks must be an array.");
        if (requireExecutable && tasks.GetArrayLength() == 0)
            throw new ArgumentException("A published task workflow must contain at least one task.");

        var dependencies = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tasks.EnumerateArray())
        {
            var name = task.ValueKind switch
            {
                JsonValueKind.String => task.GetString()?.Trim(),
                JsonValueKind.Object when task.TryGetProperty("name", out var taskName) && taskName.ValueKind == JsonValueKind.String => taskName.GetString()?.Trim(),
                _ => null
            };
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Every workflow task must have a name.");
            if (name.Length > 160)
                throw new ArgumentException("Workflow task names cannot exceed 160 characters.");

            string[] taskDependencies = [];
            if (task.ValueKind == JsonValueKind.Object)
            {
                foreach (var propertyName in new[] { "assignedTo", "escalateTo", "branch", "join" })
                {
                    if (!task.TryGetProperty(propertyName, out var value) || value.ValueKind == JsonValueKind.Null) continue;
                    if (value.ValueKind != JsonValueKind.String || (value.GetString()?.Length ?? 0) > 200)
                        throw new ArgumentException($"Task '{name}' property '{propertyName}' must be text no longer than 200 characters.");
                }
                foreach (var propertyName in new[] { "dueAt", "escalateAt" })
                {
                    if (!task.TryGetProperty(propertyName, out var value) || value.ValueKind == JsonValueKind.Null) continue;
                    if (value.ValueKind != JsonValueKind.String ||
                        !DateTimeOffset.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None, out _))
                        throw new ArgumentException($"Task '{name}' property '{propertyName}' must be a valid ISO date and time.");
                }
                if (task.TryGetProperty("dependsOn", out var dependsOn) && dependsOn.ValueKind != JsonValueKind.Null)
                {
                    if (dependsOn.ValueKind != JsonValueKind.String)
                        throw new ArgumentException($"Dependencies for '{name}' must be a comma-separated string.");
                    taskDependencies = (dependsOn.GetString() ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (!string.IsNullOrWhiteSpace(dependsOn.GetString()) && taskDependencies.Length == 0)
                        throw new ArgumentException($"Task '{name}' has a dependency value that contains no task names.");
                    if (taskDependencies.Distinct(StringComparer.OrdinalIgnoreCase).Count() != taskDependencies.Length)
                        throw new ArgumentException($"Task '{name}' contains duplicate dependencies.");
                }
                if (task.TryGetProperty("maxRetries", out var retries) && (!retries.TryGetInt32(out var retryCount) || retryCount is < 0 or > 20))
                    throw new ArgumentException($"MaxRetries for '{name}' must be between 0 and 20.");
            }
            if (!dependencies.TryAdd(name, taskDependencies))
                throw new ArgumentException($"Workflow task name '{name}' is duplicated.");
        }

        foreach (var (name, taskDependencies) in dependencies)
            foreach (var dependency in taskDependencies)
                if (!dependencies.ContainsKey(dependency) || string.Equals(name, dependency, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"Task '{name}' depends on an unknown task or itself: '{dependency}'.");

        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool HasCycle(string name)
        {
            if (visited.Contains(name)) return false;
            if (!visiting.Add(name)) return true;
            foreach (var dependency in dependencies[name])
                if (HasCycle(dependency)) return true;
            visiting.Remove(name);
            visited.Add(name);
            return false;
        }
        if (dependencies.Keys.Any(HasCycle))
            throw new ArgumentException("Workflow task dependencies cannot contain a cycle.");
    }

    private async Task ValidateWorkflowTriggerObjectAsync(Guid tenantId, Guid applicationId, string definitionJson,
        CancellationToken token)
    {
        if (!WorkflowGraphInterpreter.HasGraph(definitionJson)) return;
        using var definition = JsonDocument.Parse(definitionJson);
        var trigger = definition.RootElement.GetProperty("nodes").EnumerateArray()
            .Single(node => node.TryGetProperty("type", out var type) && type.GetString() == "trigger");
        if (!trigger.TryGetProperty("settings", out var settings) ||
            !settings.TryGetProperty("objectId", out var objectIdValue) ||
            string.IsNullOrWhiteSpace(objectIdValue.ToString())) return;
        if (!Guid.TryParse(objectIdValue.ToString(), out var objectId) ||
            !await db.Objects.AnyAsync(x => x.Id == objectId && x.TenantId == tenantId &&
                x.ApplicationId == applicationId && x.RecordState == RecordState.Active, token))
            throw new ArgumentException("The workflow trigger data object must be active and belong to this application.");
    }

    public async Task<IReadOnlyList<string>> ValidateWorkflowBindingsAsync(Guid tenantId,
        Guid applicationId, string workflowName, string definitionJson, CancellationToken token)
    {
        await ValidateWorkflowTriggerObjectAsync(tenantId, applicationId, definitionJson, token);
        return await ValidateWorkflowGraphBindingsAsync(tenantId, applicationId, workflowName, definitionJson, token);
    }

    private async Task<IReadOnlyList<string>> ValidateWorkflowGraphBindingsAsync(Guid tenantId, Guid applicationId,
        string workflowName, string definitionJson, CancellationToken token)
    {
        if (!WorkflowGraphInterpreter.HasGraph(definitionJson)) return [];
        var graph = WorkflowGraphInterpreter.Parse(definitionJson);
        var objects = await db.Objects.AsNoTracking().Include(item => item.Fields)
            .Where(item => item.TenantId == tenantId && item.ApplicationId == applicationId &&
                item.RecordState == RecordState.Active)
            .ToListAsync(token);
        var triggerObjects = graph.TriggerObjectId is Guid triggerObjectId
            ? objects.Where(item => item.Id == triggerObjectId).ToArray()
            : objects.ToArray();
        var errors = new List<string>();

        var connectorIds = graph.ConnectorReferences().Distinct().ToArray();
        if (connectorIds.Length > 0)
        {
            var availableConnectorIds = await db.Connectors.AsNoTracking().Where(connector =>
                    connector.TenantId == tenantId && connector.ApplicationId == applicationId &&
                    connectorIds.Contains(connector.Id) && connector.Enabled &&
                    (connector.Type.ToLower() == "http" || connector.Type.ToLower() == "rest"))
                .Select(connector => connector.Id).ToListAsync(token);
            foreach (var connectorId in connectorIds.Except(availableConnectorIds))
                errors.Add($"Workflow '{workflowName}' references connector '{connectorId}' which is missing, disabled, unsupported, or belongs to another application.");
        }

        foreach (var reference in graph.ConditionFieldReferences())
        {
            if (triggerObjects.Length == 0 || triggerObjects.Any(item =>
                    !item.Fields.Any(field => string.Equals(field.Key, reference.FieldKey, StringComparison.OrdinalIgnoreCase))))
                errors.Add($"Workflow '{workflowName}' condition '{reference.NodeTitle}' references field '{reference.FieldKey}', which is not available on every data object used by its trigger.");
        }
        foreach (var reference in graph.ActionTemplateFieldReferences())
        {
            if (triggerObjects.Length == 0 || triggerObjects.Any(item =>
                    !item.Fields.Any(field => string.Equals(field.Key, reference.FieldKey, StringComparison.OrdinalIgnoreCase))))
                errors.Add($"Workflow '{workflowName}' action '{reference.NodeTitle}' references field '{reference.FieldKey}', which is not available on every data object used by its trigger.");
        }
        foreach (var reference in graph.DataUpdateFieldReferences())
        {
            if (triggerObjects.Length == 0 || triggerObjects.Any(item =>
                    !item.Fields.Any(field => string.Equals(field.Key, reference.FieldKey, StringComparison.OrdinalIgnoreCase) &&
                        field.RecordState == RecordState.Active &&
                        !field.ReadOnly && !FormRuntimeService.IsCalculated(field))))
                errors.Add($"Workflow '{workflowName}' data update '{reference.NodeTitle}' targets field '{reference.FieldKey}', which must be writable and available on every data object used by its trigger.");
        }
        foreach (var reference in graph.DynamicApprovalAssigneeFieldReferences())
        {
            if (triggerObjects.Length == 0 || triggerObjects.Any(item =>
                    !item.Fields.Any(field => string.Equals(field.Key, reference.FieldKey, StringComparison.OrdinalIgnoreCase) &&
                        field.Type == BuilderFieldType.User)))
                errors.Add($"Workflow '{workflowName}' approval '{reference.NodeTitle}' uses dynamic assignee field '{reference.FieldKey}', which must be a User field available on every data object used by its trigger.");
        }
        foreach (var assignee in graph.StaticApplicationAssignees())
        {
            var isActiveUser = Guid.TryParse(assignee, out var assignedUserId) &&
                await db.ApplicationMemberships.AsNoTracking().AnyAsync(m => m.TenantId == tenantId &&
                    m.ApplicationId == applicationId && m.UserId == assignedUserId && m.IsActive &&
                    m.RecordState == RecordState.Active && m.User.IsActive && m.User.DisabledAt == null &&
                    m.User.RecordState == RecordState.Active, token);
            var isActiveRole = !isActiveUser && await db.ApplicationRoles.AsNoTracking().AnyAsync(role =>
                role.TenantId == tenantId && role.Key.ToLower() == assignee.ToLower() && role.IsActive &&
                role.RecordState == RecordState.Active &&
                (db.ApplicationMemberships.Any(m => m.TenantId == tenantId && m.ApplicationId == applicationId &&
                     m.IsActive && m.RecordState == RecordState.Active && m.Role.ToLower() == role.Key.ToLower() &&
                     m.User.IsActive && m.User.DisabledAt == null && m.User.RecordState == RecordState.Active) ||
                 db.GroupRoleAssignments.Any(assignment => assignment.TenantId == tenantId &&
                     assignment.ApplicationId == applicationId && assignment.RoleId == role.Id &&
                     assignment.IsActive && assignment.RecordState == RecordState.Active &&
                     assignment.Group.IsActive && assignment.Group.RecordState == RecordState.Active &&
                     db.UserGroupMemberships.Any(member => member.TenantId == tenantId &&
                         member.GroupId == assignment.GroupId && member.IsActive &&
                         member.RecordState == RecordState.Active && member.User.IsActive &&
                         member.User.DisabledAt == null && member.User.RecordState == RecordState.Active))), token);
            if (!isActiveUser && !isActiveRole)
                errors.Add($"Workflow '{workflowName}' assigns an approval or alert to '{assignee}', which is not an active user or role in this application.");
        }
        return errors;
    }

    public async Task<bool> CompleteWorkflowTask(CompleteWorkflowTaskRequest request, CancellationToken token)
    {
        var task = await db.WorkflowTasks.Include(x => x.WorkflowInstance).SingleOrDefaultAsync(x => x.Id == request.TaskId && x.TenantId == request.TenantId, token);
        if (task is null) return false;
        if (!task.Completed)
        {
            task.Completed = true;
        }

        // An instance is complete only when every task is complete. This also
        // makes repeated completion requests idempotent and prevents a workflow
        // with multiple tasks from being closed prematurely.
        var remaining = await db.WorkflowTasks.AnyAsync(x =>
            x.WorkflowInstanceId == task.WorkflowInstanceId && !x.Completed, token);
        if (!remaining)
        {
            task.WorkflowInstance.Status = WorkflowInstanceStatus.Completed;
            task.WorkflowInstance.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(token); return true;
    }
}
