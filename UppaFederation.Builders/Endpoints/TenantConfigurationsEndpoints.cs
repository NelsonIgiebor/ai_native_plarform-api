using UppaFederation.Builders.Data.Domain;
using UppaFederation.Integrations.Contracts;

namespace UppaFederation.Builders.Endpoints;

public sealed class TenantConfigurationsEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/tenant-configurations").WithTags("Tenant Configurations").RequireAuthorization();

        // Private service-to-service bootstrap endpoint. Only active Logo integration records are exposed,
        // and access is protected by a dedicated Aspire secret rather than a user JWT.
        endpoints.MapGet("/internal/integrations/logo-settings", async (HttpContext http, BuilderDbContext db, IConfiguration configuration, CancellationToken token) =>
        {
            var expected = configuration["Integrations:LogoSettingsSyncApiKey"];
            var supplied = http.Request.Headers["X-Logo-Settings-Sync-Key"].ToString();
            if (!LogoSyncSecretEquals(expected, supplied)) return Results.Unauthorized();

            http.Response.Headers.CacheControl = "no-store, private";
            http.Response.Headers.Pragma = "no-cache";
            var records = await db.TenantIntegrationConfigurations.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.RecordState == RecordState.Active &&
                    (EF.Functions.ILike(x.ProviderKey, "%logo%") || EF.Functions.ILike(x.Name, "%logo%")) &&
                    (x.IntegrationType == IntegrationType.Api || x.IntegrationType == IntegrationType.DbServer))
                .Select(x => new LogoSettingsSyncRecord(x.TenantId, x.ApplicationId, x.IntegrationType, x.ProviderKey,
                    x.ConfigurationJson, x.Port, x.UserName, x.Password, x.Token, x.ConnectionString, x.DatabaseName, x.EnableSsl))
                .Take(500)
                .ToListAsync(token);
            return Results.Ok(records);
        }).AllowAnonymous().WithTags("Internal integration sync");

        group.MapGet("/canonical-models", async (BuilderDbContext db, CancellationToken token) =>
            Results.Ok(await CanonicalModelCatalogStore.GetActiveAsync(db, token)));
        group.MapGet("/canonical-models/{version:int}", async (int version, BuilderDbContext db, CancellationToken token) =>
        {
            var catalog = await CanonicalModelCatalogStore.GetVersionAsync(db, version, token);
            return catalog is null ? Results.NotFound() : Results.Ok(catalog);
        });

        group.MapGet("/tenants", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!IsAdmin(user)) return Results.Forbid();
            var query = db.Tenants.AsNoTracking().Where(x => x.RecordState != RecordState.Deleted);
            if (!BuilderRoleNames.IsSystemAdmin(user))
            {
                if (!TryTenant(user, out var tenantId)) return Results.Forbid();
                query = query.Where(x => x.TenantId == tenantId);
            }
            return Results.Ok(await query.OrderBy(x => x.Name).Select(x => new TenantDto(x.TenantId, x.Name, x.RecordState)).ToListAsync(token));
        });

        group.MapGet("/tenants/{tenantId:guid}/smtp", async (Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            if (!await TenantIsActive(db, tenantId, token)) return Results.NotFound("Tenant not found.");
            var smtp = await db.TenantSmtpConfigurations.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId, token);
            return smtp is null ? Results.NoContent() : Results.Ok(ToSmtpDto(smtp));
        });

        group.MapPut("/tenants/{tenantId:guid}/smtp", async (Guid tenantId, SaveSmtpRequest body, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            if (string.IsNullOrWhiteSpace(body.Host) || string.IsNullOrWhiteSpace(body.From) || body.Port is < 1 or > 65535)
                return Results.BadRequest("SMTP host, sender address, and a valid port are required.");
            if (!await db.Tenants.AnyAsync(x => x.TenantId == tenantId && x.RecordState != RecordState.Deleted, token)) return Results.NotFound("Tenant not found.");
            var smtp = await db.TenantSmtpConfigurations.SingleOrDefaultAsync(x => x.TenantId == tenantId, token);
            if (smtp is null) { smtp = new TenantSmtpConfiguration { TenantId = tenantId }; db.TenantSmtpConfigurations.Add(smtp); }
            smtp.Host = body.Host.Trim(); smtp.Port = body.Port; smtp.From = body.From.Trim(); smtp.DisplayName = body.DisplayName?.Trim();
            smtp.UserName = body.UserName?.Trim(); smtp.EnableSsl = body.EnableSsl; smtp.UseStartTls = body.UseStartTls;
            if (body.ClearPassword) smtp.Password = null;
            else if (!string.IsNullOrWhiteSpace(body.Password)) smtp.Password = body.Password;
            smtp.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
            return Results.Ok(ToSmtpDto(smtp));
        });

        group.MapDelete("/tenants/{tenantId:guid}/smtp", async (Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            if (!await TenantIsActive(db, tenantId, token)) return Results.NotFound("Tenant not found.");
            var smtp = await db.TenantSmtpConfigurations.SingleOrDefaultAsync(x => x.TenantId == tenantId, token);
            if (smtp is null) return Results.NotFound();
            db.TenantSmtpConfigurations.Remove(smtp);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

        group.MapGet("/tenants/{tenantId:guid}/integrations", async (Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            if (!await TenantIsActive(db, tenantId, token)) return Results.NotFound("Tenant not found.");
            return Results.Ok(await db.TenantIntegrationConfigurations.AsNoTracking().Where(x => x.TenantId == tenantId)
                .OrderBy(x => x.Name).Select(x => new IntegrationDto(x.Id, x.TenantId, x.ApplicationId, x.Name, x.ProviderKey, x.ConfigurationJson, x.IntegrationType,
                    x.Port, x.UserName, x.DatabaseName, x.EnableSsl, !string.IsNullOrEmpty(x.Password),
                    !string.IsNullOrEmpty(x.Token), !string.IsNullOrEmpty(x.ConnectionString), x.TenantTableMappings.Count))
                .ToListAsync(token));
        });

        // Runtime credentials are returned only to an authenticated caller with
        // execute permission, and only for the exact tenant/application tuple.
        endpoints.MapGet("/tenant-configurations/tenants/{tenantId:guid}/integrations/{integrationId:guid}/runtime",
            async (Guid tenantId, Guid integrationId, Guid applicationId, ClaimsPrincipal user, HttpContext http, BuilderDbContext db, BuilderAuthorizationService authorization, CancellationToken token) =>
            {
                if (!TryTenant(user, out var callerTenantId) || callerTenantId != tenantId)
                    return Results.Forbid();

                if (!await CanExecuteIntegration(tenantId, applicationId, user, db, authorization, token))
                    return Results.Forbid();

                var integration = await db.TenantIntegrationConfigurations.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == integrationId && x.TenantId == tenantId && x.ApplicationId == applicationId && x.RecordState == RecordState.Active)
                    .Select(x => new IntegrationRuntimeDto(x.Id, x.TenantId, x.ApplicationId, x.Name, x.ProviderKey,
                        x.ConfigurationJson, x.UserName, x.Password, x.Token, x.ConnectionString, x.DatabaseName))
                    .SingleOrDefaultAsync(token);
                if (integration is null) return Results.NotFound();

                http.Response.Headers.CacheControl = "no-store, private";
                http.Response.Headers.Pragma = "no-cache";
                return Results.Ok(integration);
            }).RequireAuthorization(PublishedApplicationRuntimeAuthorization.Policy).WithTags("Tenant integration runtime");

        endpoints.MapGet("/tenant-configurations/tenants/{tenantId:guid}/integrations/runtime",
            async (Guid tenantId, Guid applicationId, ClaimsPrincipal user, HttpContext http, BuilderDbContext db, BuilderAuthorizationService authorization, CancellationToken token) =>
            {
                if (!TryTenant(user, out var callerTenantId) || callerTenantId != tenantId)
                    return Results.Forbid();

                if (!await CanExecuteIntegration(tenantId, applicationId, user, db, authorization, token))
                    return Results.Forbid();

                var integrations = await db.TenantIntegrationConfigurations.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.RecordState == RecordState.Active)
                    .OrderBy(x => x.Name)
                    .Take(100)
                    .Select(x => new IntegrationRuntimeDescriptor(x.Id, x.TenantId, x.ApplicationId, x.Name, x.ProviderKey, x.ConfigurationJson))
                    .ToListAsync(token);

                http.Response.Headers.CacheControl = "no-store, private";
                http.Response.Headers.Pragma = "no-cache";
                return Results.Ok(integrations);
            }).RequireAuthorization(PublishedApplicationRuntimeAuthorization.Policy).WithTags("Tenant integration runtime");

        group.MapPost("/tenants/{tenantId:guid}/integrations", async (Guid tenantId, SaveIntegrationRequest body, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            var error = await ValidateIntegration(body, tenantId, db, token, null);
            if (error is not null) return Results.BadRequest(error);
            var entity = new TenantIntegrationConfiguration { TenantId = tenantId };
            ApplyIntegration(entity, body);
            db.TenantIntegrationConfigurations.Add(entity);
            await db.SaveChangesAsync(token);
            return Results.Created($"/builder/tenant-configurations/tenants/{tenantId}/integrations/{entity.Id}", ToIntegrationDto(entity));
        });

        group.MapPut("/tenants/{tenantId:guid}/integrations/{integrationId:guid}", async (Guid tenantId, Guid integrationId, SaveIntegrationRequest body, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            var error = await ValidateIntegration(body, tenantId, db, token, integrationId);
            if (error is not null) return Results.BadRequest(error);
            var entity = await db.TenantIntegrationConfigurations.SingleOrDefaultAsync(x => x.Id == integrationId && x.TenantId == tenantId, token);
            if (entity is null) return Results.NotFound();
            ApplyIntegration(entity, body);
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
            return Results.Ok(ToIntegrationDto(entity));
        });

        group.MapDelete("/tenants/{tenantId:guid}/integrations/{integrationId:guid}", async (Guid tenantId, Guid integrationId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            var entity = await db.TenantIntegrationConfigurations.SingleOrDefaultAsync(x => x.Id == integrationId && x.TenantId == tenantId, token);
            if (entity is null) return Results.NotFound();
            db.TenantIntegrationConfigurations.Remove(entity);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

        group.MapGet("/tenants/{tenantId:guid}/integrations/{integrationId:guid}/mappings", async (Guid tenantId, Guid integrationId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            if (!await TenantIsActive(db, tenantId, token)) return Results.NotFound("Tenant not found.");
            if (!await db.TenantIntegrationConfigurations.AnyAsync(x => x.Id == integrationId && x.TenantId == tenantId, token)) return Results.NotFound();
            return Results.Ok(await db.TenantTableMappings.AsNoTracking().Where(x => x.TenantId == tenantId && x.TenantIntegrationConfigurationId == integrationId)
                .OrderBy(x => x.CanonicalEntityKey).ThenBy(x => x.CanonicalFieldKey).ThenBy(x => x.SourceFieldName)
                .Select(x => new MappingDto(x.Id, x.TenantIntegrationConfigurationId, x.SourceFieldName,
                    x.SourceFieldDescription, x.DestinationFieldName, x.CanonicalEntityKey, x.CanonicalFieldKey,
                    x.CanonicalModelVersion, x.TransformationJson)).ToListAsync(token));
        });

        group.MapPost("/tenants/{tenantId:guid}/integrations/{integrationId:guid}/mappings", async (Guid tenantId, Guid integrationId, SaveMappingRequest body, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            var validationCatalog = await ResolveMappingCatalog(db, body, token);
            if (validationCatalog.Error is not null) return Results.BadRequest(validationCatalog.Error);
            var validationError = ValidateMapping(body, validationCatalog.Catalog!);
            if (validationError is not null) return Results.BadRequest(validationError);
            if (!await db.TenantIntegrationConfigurations.AnyAsync(x => x.Id == integrationId && x.TenantId == tenantId, token)) return Results.NotFound("Integration not found.");
            var entity = new TenantTableMapping { TenantId = tenantId, TenantIntegrationConfigurationId = integrationId,
                SourceFieldName = body.SourceFieldName.Trim(), SourceFieldDescription = body.SourceFieldDescription?.Trim(),
                DestinationFieldName = body.DestinationFieldName.Trim(), CanonicalEntityKey = NormalizeOptional(body.CanonicalEntityKey),
                CanonicalFieldKey = NormalizeOptional(body.CanonicalFieldKey),
                CanonicalModelVersion = string.IsNullOrWhiteSpace(body.CanonicalEntityKey) ? null : validationCatalog.Catalog!.Version,
                TransformationJson = NormalizeOptional(body.TransformationJson) };
            db.TenantTableMappings.Add(entity);
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException
                { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            { return Results.Conflict("A mapping already exists for this canonical field or source/destination pair."); }
            return Results.Created($"/builder/tenant-configurations/tenants/{tenantId}/integrations/{integrationId}/mappings/{entity.Id}",
                new MappingDto(entity.Id, integrationId, entity.SourceFieldName, entity.SourceFieldDescription, entity.DestinationFieldName,
                    entity.CanonicalEntityKey, entity.CanonicalFieldKey, entity.CanonicalModelVersion, entity.TransformationJson));
        });

        group.MapPut("/tenants/{tenantId:guid}/integrations/{integrationId:guid}/mappings/{mappingId:guid}", async (Guid tenantId, Guid integrationId, Guid mappingId, SaveMappingRequest body, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            var validationCatalog = await ResolveMappingCatalog(db, body, token);
            if (validationCatalog.Error is not null) return Results.BadRequest(validationCatalog.Error);
            var validationError = ValidateMapping(body, validationCatalog.Catalog!);
            if (validationError is not null) return Results.BadRequest(validationError);
            var entity = await db.TenantTableMappings.SingleOrDefaultAsync(x => x.Id == mappingId && x.TenantId == tenantId && x.TenantIntegrationConfigurationId == integrationId, token);
            if (entity is null) return Results.NotFound();
            entity.SourceFieldName = body.SourceFieldName.Trim(); entity.SourceFieldDescription = body.SourceFieldDescription?.Trim();
            entity.DestinationFieldName = body.DestinationFieldName.Trim(); entity.CanonicalEntityKey = NormalizeOptional(body.CanonicalEntityKey);
            entity.CanonicalFieldKey = NormalizeOptional(body.CanonicalFieldKey);
            entity.CanonicalModelVersion = string.IsNullOrWhiteSpace(body.CanonicalEntityKey) ? null : validationCatalog.Catalog!.Version;
            entity.TransformationJson = NormalizeOptional(body.TransformationJson);
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException
                { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            { return Results.Conflict("A mapping already exists for this canonical field or source/destination pair."); }
            return Results.Ok(new MappingDto(entity.Id, integrationId, entity.SourceFieldName, entity.SourceFieldDescription,
                entity.DestinationFieldName, entity.CanonicalEntityKey, entity.CanonicalFieldKey,
                entity.CanonicalModelVersion, entity.TransformationJson));
        });

        group.MapPost("/tenants/{tenantId:guid}/integrations/{integrationId:guid}/mappings/preview",
            async (Guid tenantId, Guid integrationId, MappingPreviewRequest body, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
            {
                if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
                tenantId = currentTenantId;
                if (string.IsNullOrWhiteSpace(body.SampleJson) || body.SampleJson.Length > 32768)
                    return Results.BadRequest("Sample JSON is required and must be at most 32 KiB.");
                if (!await db.TenantIntegrationConfigurations.AnyAsync(x => x.Id == integrationId && x.TenantId == tenantId, token))
                    return Results.NotFound("Integration not found.");
                JsonDocument sample;
                try { sample = JsonDocument.Parse(body.SampleJson, new JsonDocumentOptions { MaxDepth = 16 }); }
                catch (JsonException) { return Results.BadRequest("Sample must be valid JSON."); }
                using (sample)
                {
                    if (sample.RootElement.ValueKind != JsonValueKind.Object)
                        return Results.BadRequest("Sample must be a JSON object representing one ERP record.");
                    var mappings = await db.TenantTableMappings.AsNoTracking()
                        .Where(x => x.TenantId == tenantId && x.TenantIntegrationConfigurationId == integrationId &&
                            x.CanonicalEntityKey == body.EntityKey && x.CanonicalFieldKey != null)
                        .ToListAsync(token);
                    var activeCatalog = await CanonicalModelCatalogStore.GetActiveAsync(db, token);
                    var mappedVersions = mappings.Select(x => x.CanonicalModelVersion ?? activeCatalog.Version).Distinct().ToArray();
                    if (mappedVersions.Length > 1)
                        return Results.Conflict("Mappings for this entity use different canonical versions. Update them to one version before previewing.");
                    var modelVersion = mappedVersions.FirstOrDefault(activeCatalog.Version);
                    var catalog = await CanonicalModelCatalogStore.GetVersionAsync(db, modelVersion, token);
                    if (catalog is null) return Results.Conflict("The canonical version used by these mappings is unavailable.");
                    if (!catalog.Entities.Any(x => string.Equals(x.Key, body.EntityKey, StringComparison.OrdinalIgnoreCase)))
                        return Results.BadRequest("Choose an entity that exists in the mappings' canonical version.");
                    var preview = CanonicalRecordMapperV1.Preview(catalog, body.EntityKey, sample.RootElement,
                        mappings.Select(x => new CanonicalFieldMapV1(x.SourceFieldName, x.CanonicalFieldKey!, x.TransformationJson)).ToArray());
                    return Results.Ok(preview);
                }
            });

        group.MapDelete("/tenants/{tenantId:guid}/integrations/{integrationId:guid}/mappings/{mappingId:guid}", async (Guid tenantId, Guid integrationId, Guid mappingId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!TryResolveTenantId(user, tenantId, out var currentTenantId)) return Results.Forbid();
            tenantId = currentTenantId;
            var entity = await db.TenantTableMappings.SingleOrDefaultAsync(x => x.Id == mappingId && x.TenantId == tenantId && x.TenantIntegrationConfigurationId == integrationId, token);
            if (entity is null) return Results.NotFound();
            db.TenantTableMappings.Remove(entity);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });
    }

    private static async Task<(CanonicalModelDocumentV1? Catalog, string? Error)> ResolveMappingCatalog(
        BuilderDbContext db, SaveMappingRequest body, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(body.CanonicalEntityKey))
            return (await CanonicalModelCatalogStore.GetActiveAsync(db, token), null);
        var version = body.CanonicalModelVersion ?? (await CanonicalModelCatalogStore.GetActiveAsync(db, token)).Version;
        var catalog = await CanonicalModelCatalogStore.GetVersionAsync(db, version, token);
        return catalog is null ? (null, "Choose a published canonical model version.") : (catalog, null);
    }

    private static string? ValidateMapping(SaveMappingRequest body, CanonicalModelDocumentV1 catalog)
    {
        if (string.IsNullOrWhiteSpace(body.SourceFieldName) || body.SourceFieldName.Trim().Length > 160 ||
            string.IsNullOrWhiteSpace(body.DestinationFieldName) || body.DestinationFieldName.Trim().Length > 160)
            return "Source and destination field names are required and must be at most 160 characters.";
        if (string.IsNullOrWhiteSpace(body.CanonicalEntityKey) != string.IsNullOrWhiteSpace(body.CanonicalFieldKey))
            return "Choose both a canonical entity and field, or leave both empty for a legacy mapping.";
        if (!string.IsNullOrWhiteSpace(body.CanonicalEntityKey) &&
            catalog.Entities.FirstOrDefault(x => string.Equals(x.Key, body.CanonicalEntityKey, StringComparison.OrdinalIgnoreCase))?
                .Fields.FirstOrDefault(x => string.Equals(x.Key, body.CanonicalFieldKey, StringComparison.OrdinalIgnoreCase)) is null)
            return "The selected canonical entity or field is not supported.";
        if (body.TransformationJson is { Length: > 4096 }) return "Transformation configuration must be at most 4 KiB.";
        if (!string.IsNullOrWhiteSpace(body.TransformationJson))
        {
            try
            {
                using var transformation = JsonDocument.Parse(body.TransformationJson);
                if (transformation.RootElement.ValueKind != JsonValueKind.Object ||
                    transformation.RootElement.EnumerateObject().Any(x => !x.NameEquals("valueMap")) ||
                    transformation.RootElement.TryGetProperty("valueMap", out var valueMap) && valueMap.ValueKind != JsonValueKind.Object)
                    return "Transformation must be a JSON object containing only an optional valueMap object.";
            }
            catch (JsonException) { return "Transformation configuration must be valid JSON."; }
        }
        return null;
    }

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsAdmin(ClaimsPrincipal user) => BuilderRoleNames.IsSystemAdmin(user) || user.IsInRole(BuilderRoleNames.TenantAdmin);
    private static async Task<bool> CanExecuteIntegration(Guid tenantId, Guid applicationId, ClaimsPrincipal user,
        BuilderDbContext db, BuilderAuthorizationService authorization, CancellationToken token)
    {
        var application = await db.Applications.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);
        if (application is null) return false;
        if (user.HasClaim("builder_user", "true"))
            return PublishedApplicationRuntimeAuthorization.MatchesApplication(user, tenantId, applicationId) &&
                   await authorization.HasMenuPermission(tenantId, applicationId, "integrations.execute", user, token);
        return (BuilderRoleNames.IsSystemAdmin(user) || user.IsInRole(BuilderRoleNames.TenantAdmin) || user.HasClaim("permissions", "integrations.execute")) &&
               ApplicationEditingPolicy.CanView(user, application);
    }
    private static bool TryTenant(ClaimsPrincipal user, out Guid tenantId)
    {
        foreach (var claimType in new[] { "tenant_id", "tenantId", "company_id", "companyId" })
            if (Guid.TryParse(user.FindFirstValue(claimType), out tenantId) && tenantId != Guid.Empty)
                return true;

        tenantId = Guid.Empty;
        return false;
    }
    private static bool TryResolveTenantId(ClaimsPrincipal user, Guid requestedTenantId, out Guid tenantId)
    {
        if (BuilderRoleNames.IsSystemAdmin(user))
        {
            tenantId = requestedTenantId;
            return true;
        }

        if (user.IsInRole(BuilderRoleNames.TenantAdmin) && TryTenant(user, out var currentTenantId) && currentTenantId == requestedTenantId)
        {
            tenantId = currentTenantId;
            return true;
        }

        tenantId = Guid.Empty;
        return false;
    }
    private static Task<bool> TenantIsActive(BuilderDbContext db, Guid tenantId, CancellationToken token) =>
        db.Tenants.AnyAsync(x => x.TenantId == tenantId && x.RecordState != RecordState.Deleted, token);

    private static TenantSmtpDto ToSmtpDto(TenantSmtpConfiguration x) => new(x.TenantId, x.Host, x.Port, x.UserName, x.From, x.DisplayName, x.EnableSsl, x.UseStartTls, !string.IsNullOrEmpty(x.Password));
    private static IntegrationDto ToIntegrationDto(TenantIntegrationConfiguration x) => new(x.Id, x.TenantId, x.ApplicationId, x.Name, x.ProviderKey, x.ConfigurationJson, x.IntegrationType, x.Port, x.UserName, x.DatabaseName, x.EnableSsl, !string.IsNullOrEmpty(x.Password), !string.IsNullOrEmpty(x.Token), !string.IsNullOrEmpty(x.ConnectionString), x.TenantTableMappings.Count);

    private static async Task<string?> ValidateIntegration(SaveIntegrationRequest body, Guid tenantId, BuilderDbContext db, CancellationToken token, Guid? currentId)
    {
        if (string.IsNullOrWhiteSpace(body.Name) || body.Name.Trim().Length > 160 || body.ApplicationId == Guid.Empty || body.Port is < 1 or > 65535)
        return "Name, application, and a valid port are required.";
        if (!Enum.IsDefined(body.IntegrationType)) return "Integration type is invalid.";
        if (string.IsNullOrWhiteSpace(body.ProviderKey) || body.ProviderKey.Length > 80 ||
            !body.ProviderKey.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            return "Provider key is invalid.";
        if (string.IsNullOrWhiteSpace(body.ConfigurationJson) || body.ConfigurationJson.Length > 32768)
            return "Provider configuration is required and must be at most 32 KiB.";
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(body.ConfigurationJson);
            if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return "Provider configuration must be a JSON object.";
            if (ContainsSecretLikeKey(json.RootElement)) return "Provider configuration must not contain secrets; use the encrypted credential fields.";
        }
        catch (System.Text.Json.JsonException) { return "Provider configuration must be valid JSON."; }
        if (!await db.Applications.IgnoreQueryFilters().AnyAsync(x => x.Id == body.ApplicationId && x.TenantId == tenantId, token))
            return "The selected application does not belong to this tenant.";
        var duplicate = await db.TenantIntegrationConfigurations.AnyAsync(x => x.TenantId == tenantId && x.ApplicationId == body.ApplicationId && x.Name == body.Name.Trim() && x.Id != currentId, token);
        if (duplicate) return "An integration with this name already exists for the application.";
        return null;
    }

    private static void ApplyIntegration(TenantIntegrationConfiguration entity, SaveIntegrationRequest body)
    {
        entity.Name = body.Name.Trim(); entity.Port = body.Port; entity.UserName = body.UserName?.Trim(); entity.DatabaseName = body.DatabaseName?.Trim();
        entity.EnableSsl = body.EnableSsl; entity.ApplicationId = body.ApplicationId; entity.IntegrationType = body.IntegrationType;
        entity.ProviderKey = body.ProviderKey.Trim().ToLowerInvariant(); entity.ConfigurationJson = body.ConfigurationJson;
        if (body.ClearPassword) entity.Password = null; else if (!string.IsNullOrWhiteSpace(body.Password)) entity.Password = body.Password;
        if (body.ClearToken) entity.Token = null; else if (!string.IsNullOrWhiteSpace(body.Token)) entity.Token = body.Token;
        if (body.ClearConnectionString) entity.ConnectionString = null; else if (!string.IsNullOrWhiteSpace(body.ConnectionString)) entity.ConnectionString = body.ConnectionString;
    }

    private static bool ContainsSecretLikeKey(System.Text.Json.JsonElement element) => element.ValueKind switch
    {
        System.Text.Json.JsonValueKind.Object => element.EnumerateObject().Any(property =>
            new[] { "password", "token", "secret", "credential", "connectionstring", "apikey" }
                .Any(word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase)) || ContainsSecretLikeKey(property.Value)),
        System.Text.Json.JsonValueKind.Array => element.EnumerateArray().Any(ContainsSecretLikeKey),
        _ => false
    };

    private static bool LogoSyncSecretEquals(string? expected, string supplied)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(supplied)) return false;
        var left = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(expected));
        var right = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(supplied));
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(left, right);
    }
}

public sealed record TenantDto(Guid TenantId, string Name, RecordState RecordState);
public sealed record TenantSmtpDto(Guid TenantId, string Host, int? Port, string? UserName, string From, string? DisplayName, bool? EnableSsl, bool? UseStartTls, bool HasPassword);
public sealed record SaveSmtpRequest(string Host, int? Port, string? UserName, string From, string? DisplayName, string? Password, bool? EnableSsl, bool? UseStartTls, bool ClearPassword = false);
public sealed record IntegrationDto(Guid Id, Guid TenantId, Guid ApplicationId, string Name, string ProviderKey, string ConfigurationJson, IntegrationType IntegrationType, int? Port, string? UserName, string? DatabaseName, bool? EnableSsl, bool HasPassword, bool HasToken, bool HasConnectionString, int MappingCount);
public sealed record IntegrationRuntimeDto(Guid Id, Guid TenantId, Guid ApplicationId, string Name, string ProviderKey, string ConfigurationJson, string? UserName, string? Password, string? Token, string? ConnectionString, string? DatabaseName);
public sealed record IntegrationRuntimeDescriptor(Guid Id, Guid TenantId, Guid ApplicationId, string Name, string ProviderKey, string ConfigurationJson);
public sealed record SaveIntegrationRequest(string Name, Guid ApplicationId, IntegrationType IntegrationType, int? Port, string? UserName, string? Password, string? Token, string? ConnectionString, string? DatabaseName, bool? EnableSsl, string ProviderKey = "database.postgresql", string ConfigurationJson = "{}", bool ClearPassword = false, bool ClearToken = false, bool ClearConnectionString = false);
public sealed record MappingDto(Guid Id, Guid TenantIntegrationConfigurationId, string SourceFieldName, string? SourceFieldDescription,
    string DestinationFieldName, string? CanonicalEntityKey, string? CanonicalFieldKey, int? CanonicalModelVersion, string? TransformationJson);
public sealed record SaveMappingRequest(string SourceFieldName, string? SourceFieldDescription, string DestinationFieldName,
    string? CanonicalEntityKey = null, string? CanonicalFieldKey = null, int? CanonicalModelVersion = null, string? TransformationJson = null);
public sealed record MappingPreviewRequest(string EntityKey, string SampleJson);
public sealed record LogoSettingsSyncRecord(Guid TenantId, Guid ApplicationId, IntegrationType IntegrationType, string ProviderKey,
    string ConfigurationJson, int? Port, string? UserName, string? Password, string? Token, string? ConnectionString,
    string? DatabaseName, bool? EnableSsl);
