namespace UppaFederation.Builders.Data.Domain;

/// <summary>A system-wide immutable catalog release or the one editable draft.</summary>
public sealed class CanonicalModelCatalogVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Version { get; set; }
    public string Status { get; set; } = "Draft";
    public string CatalogJson { get; set; } = "{}";
    public string CreatedByUserId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PublishedByUserId { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}
