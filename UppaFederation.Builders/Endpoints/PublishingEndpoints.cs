using UppaFederation.Builders.Contracts;
using UppaFederation.Builders.Endpoints.Application;
using UppaFederation.Builders.Services.Published;

namespace UppaFederation.Builders.Endpoints;

public sealed class PublishingEndpoints : UppaFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapPublishingEndpoints(endpoints);

public static IEndpointRouteBuilder MapPublishingEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/applications/{applicationId:guid}/draft-preview", async (Guid applicationId, Guid tenantId, ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) => {
            if (!CrudBuilderEndpoints.CanManage(user, tenantId)) return Results.Forbid();
            var app = await db.Applications.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, app)) return Results.Forbid();
            if (app.Status != Data.Enums.DefinitionStatus.Draft) return Results.Conflict("Draft preview is only available before publishing.");
            var objects = await db.Objects.AsNoTracking().Include(x => x.Fields).Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId).ToListAsync(token);
            var ids = objects.Select(x => x.Id).ToArray();
            var bundle = new {
                app.Id, app.Name, app.ThemeJson, app.PublishedVersion,
                Modules = await db.ApplicationModules.AsNoTracking().Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId).Select(x => new { x.Id, x.ScreenId, x.ObjectId, x.FormId }).ToListAsync(token),
                Screens = await db.ApplicationScreens.AsNoTracking().Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId).Select(x => new { x.Id, x.Key, x.Title, x.HtmlContent, x.ObjectId, x.FormId, x.FormKey, x.DefinitionJson }).ToListAsync(token),
                Menus = await db.ApplicationMenuItems.AsNoTracking().Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId).Select(x => new { x.Id, x.ParentId, x.Label, x.Icon, x.PermissionKey, x.Route, x.SortOrder, x.Visible }).ToListAsync(token),
                Forms = await db.Forms.AsNoTracking().Where(x => ids.Contains(x.ObjectId) && x.TenantId == tenantId).Select(x => new { x.Id, x.ObjectId, x.Key, x.Name, x.LayoutJson }).ToListAsync(token),
                Objects = objects.Select(x => new { x.Id, Fields = x.Fields.Select(f => new { f.Key, f.Label, f.Type, f.SortOrder, f.Required, f.ReadOnly, f.ConfigurationJson }) })
            };
            // Match the published snapshot contract, including enum names and casing.
            return Results.Ok(JsonSerializer.SerializeToElement(bundle, new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
        }).RequireAuthorization().WithTags("Publishing");
        endpoints.MapPost("/applications/{applicationId:guid}/validate", async (Guid applicationId, PublishApplicationRequest request, ClaimsPrincipal user, BuilderDbContext db, BuilderMetadataService service, CancellationToken token) => {
            if (!CrudBuilderEndpoints.CanManage(user, request.TenantId)) return Results.Forbid();
            var app = await db.Applications.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == request.TenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, app)) return Results.Forbid();
            if (app.Status != Data.Enums.DefinitionStatus.Draft) return Results.Conflict("Only drafts can be validated for publishing.");
            return Results.Ok(await service.ValidateApplication(request.TenantId, applicationId, token));
        }).RequireAuthorization().WithTags("Publishing");

        endpoints.MapPost("/applications/{applicationId:guid}/publish", async (Guid applicationId, PublishApplicationRequest request, ClaimsPrincipal user, BuilderDbContext db, BuilderMetadataService service, PublishedApplicationDraftService drafts, CancellationToken token) => {
            if (!CrudBuilderEndpoints.CanManage(user, request.TenantId)) return Results.Forbid();
            var app = await db.Applications.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == request.TenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, app)) return Results.Forbid();
            if (app.Status != Data.Enums.DefinitionStatus.Draft) return Results.Conflict("Only draft applications can be published.");
            try
            {
                if (await drafts.IsPublishedForkDraftAsync(applicationId, request.TenantId, token))
                    return Results.Ok(await drafts.PublishDraftAsync(applicationId, request.TenantId,
                        ApplicationEditingPolicy.UserId(user), token, BuilderRoleNames.IsSystemAdmin(user), request.Subdomain));
                var strategy = db.Database.CreateExecutionStrategy();
                var published = await strategy.ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using var transaction = await db.Database.BeginTransactionAsync(token);
                    await TenantSubscriptionQuota.EnsureCanHostApplication(db, request.TenantId, applicationId, token,
                        BuilderRoleNames.IsSystemAdmin(user));
                    var current = await db.Applications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
                        x.Id == applicationId && x.TenantId == request.TenantId, token);
                    if (current?.Status != Data.Enums.DefinitionStatus.Draft)
                        throw new InvalidOperationException("Only draft applications can be published.");
                    var result = await service.PublishApplication(request with { ApplicationId = applicationId }, token,
                        ApplicationEditingPolicy.UserId(user));
                    await transaction.CommitAsync(token);
                    return result;
                });
                return Results.Ok(published);
            }
            catch (HostedApplicationLimitException ex)
            {
                return Results.Conflict(new { code = "hosted_app_limit_reached", message = ex.Message,
                    limit = ex.Limit, occupiedApplicationId = ex.OccupiedApplicationId,
                    occupiedApplicationName = ex.OccupiedApplicationName });
            }
            catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
        }).RequireAuthorization().WithTags("Publishing");

        endpoints.MapGet("/applications/{applicationId:guid}/source-export", async (
            Guid applicationId, Guid tenantId, string? framework, ClaimsPrincipal user, BuilderDbContext db,
            ApplicationSourceExportService exporter, CancellationToken token) =>
        {
            var isSystemAdmin = BuilderRoleNames.IsSystemAdmin(user);
            var claimTenant = user.FindFirstValue("tenant_id") ?? user.FindFirstValue("company_id") ?? user.FindFirstValue("companyId");
            if (tenantId == Guid.Empty || !isSystemAdmin &&
                (!Guid.TryParse(claimTenant, out var userTenant) || userTenant != tenantId)) return Results.Forbid();
            var app = await db.Applications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == applicationId && x.TenantId == tenantId && x.RecordState == RecordState.Active, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(user, app)) return Results.Forbid();
            var selectedFramework = ApplicationSourceExportService.NormalizeFramework(framework);
            if (selectedFramework is null)
                return Results.BadRequest(new { message = "Choose Angular, Vue, or React for source export." });
            try
            {
                var tenant = await db.Tenants.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
                    x.TenantId == tenantId && x.RecordState == RecordState.Active, token);
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                var paid = isSystemAdmin || tenant is { HasActiveSubscription: true } &&
                    tenant.SubscriptionStartsOn <= today && tenant.SubscriptionEndsOn >= today && tenant.SubscriptionMaxApplications > 0;
                if (!paid) return Results.Json(new { code = "source_export_requires_plan", message = "Source export is available on paid plans." }, statusCode: StatusCodes.Status403Forbidden);

                var (content, fileName, version) = await exporter.ExportAsync(tenantId, applicationId,
                    ApplicationEditingPolicy.UserId(user), selectedFramework, token);
                return Results.File(content, "application/zip", fileName,
                    lastModified: DateTimeOffset.UtcNow, entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{applicationId:N}-{version}\""));
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (DirectoryNotFoundException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        }).RequireAuthorization().WithTags("Publishing");

        return endpoints;
    }
}
