using UppaFederation.Builders.Data.Domain;
using UppaFederation.Builders.Services;
using UppaFederation.Integrations.Contracts;

namespace UppaFederation.Builders.Endpoints;

public sealed class CanonicalModelCatalogEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/canonical-model-catalog").WithTags("Canonical model catalog").RequireAuthorization();

        group.MapGet("/admin", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            var published = await db.CanonicalModelCatalogVersions.AsNoTracking().Where(x => x.Status == "Published")
                .OrderByDescending(x => x.Version).Select(x => new CanonicalCatalogVersionDto(x.Version, x.Status,
                    x.CatalogJson, x.CreatedByUserId, x.CreatedAt, x.PublishedByUserId, x.PublishedAt)).ToListAsync(token);
            var draft = await db.CanonicalModelCatalogVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Status == "Draft", token);
            var active = published.FirstOrDefault();
            var activeCatalog = active is null
                ? new CanonicalModelDocumentV1(CanonicalModelCatalogV1.Version, CanonicalModelCatalogV1.Entities)
                : CanonicalModelCatalogV1.ParseAndValidate(active.CatalogJson);
            return Results.Ok(new CanonicalCatalogAdminStateDto(activeCatalog,
                draft is null ? null : new CanonicalCatalogVersionDto(draft.Version, draft.Status, draft.CatalogJson,
                    draft.CreatedByUserId, draft.CreatedAt, draft.PublishedByUserId, draft.PublishedAt), published));
        });

        group.MapPut("/draft", async (SaveCanonicalCatalogDraftRequest request, ClaimsPrincipal user,
            BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            CanonicalModelDocumentV1 requested;
            try { requested = CanonicalModelCatalogV1.ParseAndValidate(request.Catalog.GetRawText()); }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            { return Results.BadRequest(new { errors = ex.Message }); }

            var latestPublished = await db.CanonicalModelCatalogVersions.AsNoTracking().Where(x => x.Status == "Published")
                .Select(x => (int?)x.Version).MaxAsync(token) ?? CanonicalModelCatalogV1.Version;
            var nextVersion = latestPublished + 1;
            var draft = await db.CanonicalModelCatalogVersions.SingleOrDefaultAsync(x => x.Status == "Draft", token);
            var actor = CurrentActor(user);
            var savedCatalog = JsonSerializer.Serialize(requested with { Version = nextVersion }, JsonOptions);
            if (draft is null)
            {
                draft = new CanonicalModelCatalogVersion
                {
                    Version = nextVersion, Status = "Draft", CatalogJson = savedCatalog,
                    CreatedByUserId = actor, CreatedAt = DateTimeOffset.UtcNow
                };
                db.CanonicalModelCatalogVersions.Add(draft);
            }
            else
            {
                draft.Version = nextVersion;
                draft.CatalogJson = savedCatalog;
                draft.CreatedByUserId = actor;
                draft.CreatedAt = DateTimeOffset.UtcNow;
            }
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            { return Results.Conflict("The catalog draft changed concurrently. Reload the page and try again."); }
            return Results.Ok(new CanonicalCatalogVersionDto(draft.Version, draft.Status, draft.CatalogJson,
                draft.CreatedByUserId, draft.CreatedAt, null, null));
        });

        group.MapPost("/publish", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            var draft = await db.CanonicalModelCatalogVersions.SingleOrDefaultAsync(x => x.Status == "Draft", token);
            if (draft is null) return Results.Conflict("Save a catalog draft before publishing.");
            try { _ = CanonicalModelCatalogV1.ParseAndValidate(draft.CatalogJson); }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            { return Results.BadRequest(new { errors = ex.Message }); }
            draft.Status = "Published";
            draft.PublishedByUserId = CurrentActor(user);
            draft.PublishedAt = DateTimeOffset.UtcNow;
            try { await db.SaveChangesAsync(token); }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            { return Results.Conflict("A catalog version was published concurrently. Reload and try again."); }
            return Results.Ok(new CanonicalCatalogVersionDto(draft.Version, draft.Status, draft.CatalogJson,
                draft.CreatedByUserId, draft.CreatedAt, draft.PublishedByUserId, draft.PublishedAt));
        });

        group.MapDelete("/draft", async (ClaimsPrincipal user, BuilderDbContext db, CancellationToken token) =>
        {
            if (!BuilderRoleNames.IsSystemAdmin(user)) return Results.Forbid();
            var draft = await db.CanonicalModelCatalogVersions.SingleOrDefaultAsync(x => x.Status == "Draft", token);
            if (draft is null) return Results.NoContent();
            db.CanonicalModelCatalogVersions.Remove(draft);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });
    }

    private static string CurrentActor(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.Identity?.Name ?? "system-admin";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

public sealed record SaveCanonicalCatalogDraftRequest(JsonElement Catalog);
public sealed record CanonicalCatalogVersionDto(int Version, string Status, string CatalogJson, string CreatedByUserId,
    DateTimeOffset CreatedAt, string? PublishedByUserId, DateTimeOffset? PublishedAt);
public sealed record CanonicalCatalogAdminStateDto(CanonicalModelDocumentV1 Active,
    CanonicalCatalogVersionDto? Draft, IReadOnlyList<CanonicalCatalogVersionDto> PublishedVersions);
