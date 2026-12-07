using System.Security.Claims;
using System.Text.Json;
using UppaFederation.BusinessVocabulary.Contracts;
using UppaFederation.BusinessVocabulary.Validation;
using UppaFederation.Integrations.Contracts;

namespace UppaFederation.Builders.Endpoints;

public sealed class BusinessVocabularyEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/business-vocabulary").WithTags("Business vocabulary").RequireAuthorization();

        group.MapGet("/system", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            var published = await db.BusinessVocabularyVersions.AsNoTracking().Where(x => x.Status == "Published")
                .OrderByDescending(x => x.Version).Select(x => ToDto(x)).ToListAsync(token);
            var draft = await db.BusinessVocabularyVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Status == "Draft", token);
            var active = published.FirstOrDefault();
            var document = active is null ? new BusinessVocabularyDocument(1, []) : BusinessVocabularyValidator.ParseAndValidate(active.VocabularyJson);
            return Results.Ok(new { active = document, draft = draft is null ? null : ToDto(draft), publishedVersions = published });
        });

        group.MapPut("/system/draft", async (SaveSystemVocabularyRequest request, ClaimsPrincipal user,
            BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            BusinessVocabularyDocument requested;
            try
            {
                var catalog = await CanonicalModelCatalogStore.GetActiveAsync(db, token);
                requested = BusinessVocabularyValidator.ParseAndValidate(request.Vocabulary.GetRawText(), CanonicalFields(catalog));
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException) { return Results.BadRequest(new { errors = ex.Message }); }
            var latest = await db.BusinessVocabularyVersions.AsNoTracking().Where(x => x.Status == "Published")
                .Select(x => (int?)x.Version).MaxAsync(token) ?? 0;
            var draft = await db.BusinessVocabularyVersions.SingleOrDefaultAsync(x => x.Status == "Draft", token);
            var next = latest + 1;
            var json = JsonSerializer.Serialize(requested with { Version = next });
            var actor = Actor(user);
            if (draft is null)
            {
                draft = new BusinessVocabularyVersion { Version = next, VocabularyJson = json, CreatedByUserId = actor };
                db.BusinessVocabularyVersions.Add(draft);
            }
            else
            {
                draft.Version = next;
                draft.VocabularyJson = json;
                draft.CreatedByUserId = actor;
                draft.CreatedAt = DateTimeOffset.UtcNow;
            }
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            { return Results.Conflict("Vocabulary changed concurrently. Reload and try again."); }
            return Results.Ok(ToDto(draft));
        });

        group.MapPost("/system/publish", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            var draft = await db.BusinessVocabularyVersions.SingleOrDefaultAsync(x => x.Status == "Draft", token);
            if (draft is null) return Results.Conflict("Save a vocabulary draft before publishing.");
            try { _ = BusinessVocabularyValidator.ParseAndValidate(draft.VocabularyJson); }
            catch (ArgumentException ex) { return Results.BadRequest(new { errors = ex.Message }); }
            draft.Status = "Published";
            draft.PublishedByUserId = Actor(user);
            draft.PublishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
            return Results.Ok(ToDto(draft));
        });

        group.MapDelete("/system/draft", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            var draft = await db.BusinessVocabularyVersions.SingleOrDefaultAsync(x => x.Status == "Draft", token);
            if (draft is null) return Results.NoContent();
            db.BusinessVocabularyVersions.Remove(draft);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });

        group.MapGet("/tenant", async (ClaimsPrincipal user, BuilderDbContext db, BusinessVocabularyStore store, CancellationToken token) =>
        {
            if (!CanEditTenantVocabulary(user)) return Results.Forbid();
            if (!TryTenant(user, out var tenantId)) return Results.Forbid();
            var shared = await store.GetActiveSystemAsync(token);
            var published = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.Status == "Published").OrderByDescending(x => x.Version)
                .Select(x => ToDto(x)).ToListAsync(token);
            var draft = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Status == "Draft", token);
            var effective = await store.GetEffectiveAsync(tenantId, token);
            return Results.Ok(new { system = shared, active = effective, draft = draft is null ? null : ToDto(draft), published });
        });

        group.MapPut("/tenant/draft", async (SaveTenantVocabularyRequest request, ClaimsPrincipal user,
            BuilderDbContext db, BusinessVocabularyStore store, CancellationToken token) =>
        {
            if (!CanEditTenantVocabulary(user)) return Results.Forbid();
            if (!TryTenant(user, out var tenantId)) return Results.Forbid();
            var system = await store.GetActiveSystemAsync(token);
            TenantBusinessVocabularyDocument requested;
            try
            {
                requested = JsonSerializer.Deserialize<TenantBusinessVocabularyDocument>(request.Vocabulary.GetRawText(),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true })
                    ?? throw new ArgumentException("A tenant vocabulary document is required.");
                var canonical = await CanonicalModelCatalogStore.GetActiveAsync(db, token);
                var validation = BusinessVocabularyValidator.Validate(requested, system, CanonicalFields(canonical));
                if (!validation.IsValid) return Results.BadRequest(new { errors = validation.Errors });
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException) { return Results.BadRequest(new { errors = ex.Message }); }
            var latest = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.Status == "Published").Select(x => (int?)x.Version).MaxAsync(token) ?? 0;
            var draft = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Status == "Draft", token);
            var next = latest + 1;
            requested = requested with { BaseVersion = system.Version, Version = next };
            var actor = Actor(user);
            if (draft is null)
            {
                draft = new TenantBusinessVocabularyVersion { TenantId = tenantId, BaseSystemVersion = system.Version,
                    Version = next, VocabularyJson = JsonSerializer.Serialize(requested), CreatedByUserId = actor };
                db.TenantBusinessVocabularyVersions.Add(draft);
            }
            else
            {
                draft.BaseSystemVersion = system.Version;
                draft.Version = next;
                draft.VocabularyJson = JsonSerializer.Serialize(requested);
                draft.CreatedByUserId = actor;
                draft.CreatedAt = DateTimeOffset.UtcNow;
            }
            await db.SaveChangesAsync(token);
            return Results.Ok(ToDto(draft));
        });

        group.MapPost("/tenant/publish", async (ClaimsPrincipal user, BuilderDbContext db,
            BusinessVocabularyStore store, CancellationToken token) =>
        {
            if (!CanEditTenantVocabulary(user)) return Results.Forbid();
            if (!TryTenant(user, out var tenantId)) return Results.Forbid();
            var draft = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Status == "Draft", token);
            if (draft is null) return Results.Conflict("Save a tenant vocabulary draft before publishing.");
            var system = await store.GetActiveSystemAsync(token);
            TenantBusinessVocabularyDocument document;
            try
            {
                document = JsonSerializer.Deserialize<TenantBusinessVocabularyDocument>(draft.VocabularyJson)
                    ?? throw new ArgumentException("Tenant vocabulary document is empty.");
                var canonical = await CanonicalModelCatalogStore.GetActiveAsync(db, token);
                var validation = BusinessVocabularyValidator.Validate(document, system, CanonicalFields(canonical));
                if (!validation.IsValid) return Results.Conflict(new { errors = validation.Errors });
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException) { return Results.BadRequest(new { errors = ex.Message }); }
            draft.BaseSystemVersion = system.Version;
            draft.Status = "Published";
            draft.PublishedByUserId = Actor(user);
            draft.PublishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
            return Results.Ok(ToDto(draft));
        });

        group.MapDelete("/tenant/draft", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!user.IsInRole(BuilderRoleNames.TenantAdmin) && !BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            if (!TryTenant(user, out var tenantId)) return Results.Forbid();
            var draft = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Status == "Draft", token);
            if (draft is null) return Results.NoContent();
            db.TenantBusinessVocabularyVersions.Remove(draft);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });
    }

    private static VocabularyReleaseDto ToDto(BusinessVocabularyVersion x) => new(x.Version, x.Status, x.VocabularyJson, x.CreatedByUserId, x.CreatedAt, x.PublishedByUserId, x.PublishedAt);
    private static VocabularyReleaseDto ToDto(TenantBusinessVocabularyVersion x) => new(x.Version, x.Status, x.VocabularyJson, x.CreatedByUserId, x.CreatedAt, x.PublishedByUserId, x.PublishedAt, x.BaseSystemVersion);
    private static string Actor(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.Identity?.Name ?? "system";
    private static bool CanEditTenantVocabulary(ClaimsPrincipal user) =>
        BuilderRoleNames.IsSystemAdmin(user) || BuilderRoleNames.IsTenantAdmin(user);
    private static IReadOnlyCollection<CanonicalBusinessField> CanonicalFields(CanonicalModelDocumentV1 catalog) =>
        catalog.Entities.SelectMany(entity => entity.Fields.Select(field => new CanonicalBusinessField(
            new BusinessFieldReference(entity.Key, field.Key), field.DataType))).ToArray();
    private static bool TryTenant(ClaimsPrincipal user, out Guid id)
    {
        foreach (var type in new[] { "tenant_id", "tenantId", "company_id", "companyId" })
            if (Guid.TryParse(user.FindFirstValue(type), out id) && id != Guid.Empty) return true;
        id = Guid.Empty;
        return false;
    }
}

public sealed record SaveSystemVocabularyRequest(JsonElement Vocabulary);
public sealed record SaveTenantVocabularyRequest(JsonElement Vocabulary);
public sealed record VocabularyReleaseDto(int Version, string Status, string VocabularyJson, string CreatedByUserId,
    DateTimeOffset CreatedAt, string? PublishedByUserId, DateTimeOffset? PublishedAt, int? BaseSystemVersion = null);
