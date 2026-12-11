
using UppaFederation.Integrations.Contracts;

namespace UppaFederation.Builders.Services;

internal static class CanonicalModelCatalogStore
{
    /// <summary>
    /// Gets the active published canonical model.
    /// </summary>
    /// <param name="db">The database context used to query canonical model catalog versions.</param>
    /// <param name="token">The cancellation token for the asynchronous operation.</param>
    /// <returns>The latest published canonical model document, or the default catalog document when no published version exists.</returns>
    public static async Task<CanonicalModelDocumentV1> GetActiveAsync(BuilderDbContext db, CancellationToken token)
    {
        var row = await db.CanonicalModelCatalogVersions.AsNoTracking()
            .Where(x => x.Status == "Published").OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        return row is null ? new(CanonicalModelCatalogV1.Version, CanonicalModelCatalogV1.Entities)
            : CanonicalModelCatalogV1.ParseAndValidate(row.CatalogJson);
    }

    /// <summary>
    /// Retrieves the published canonical model document for the specified version.
    /// </summary>
    /// <remarks>Returns the built-in catalog for the current version when no published catalogs
    /// exist.</remarks>
    /// <param name="db">The builder database context used to query published canonical model catalogs.</param>
    /// <param name="version">The canonical model catalog version to retrieve.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The published canonical model document for the specified version, or <see langword="null"/> when no published
    /// document exists.</returns>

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
