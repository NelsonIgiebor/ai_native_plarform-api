using UppaFederation.Builders.Data.Domain;
using UppaFederation.Integrations.Contracts;

namespace UppaFederation.Builders.Services;

internal static class CanonicalModelCatalogStore
{
    public static async Task<CanonicalModelDocumentV1> GetActiveAsync(BuilderDbContext db, CancellationToken token)
    {
        var row = await db.CanonicalModelCatalogVersions.AsNoTracking()
            .Where(x => x.Status == "Published").OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        return row is null ? new(CanonicalModelCatalogV1.Version, CanonicalModelCatalogV1.Entities)
            : CanonicalModelCatalogV1.ParseAndValidate(row.CatalogJson);
    }

    public static async Task<CanonicalModelDocumentV1?> GetVersionAsync(BuilderDbContext db, int version, CancellationToken token)
    {
        if (version == CanonicalModelCatalogV1.Version &&
            !await db.CanonicalModelCatalogVersions.AnyAsync(x => x.Status == "Published", token))
            return new(CanonicalModelCatalogV1.Version, CanonicalModelCatalogV1.Entities);

        var row = await db.CanonicalModelCatalogVersions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Version == version && x.Status == "Published", token);
        return row is null ? null : CanonicalModelCatalogV1.ParseAndValidate(row.CatalogJson);
    }
}
