namespace UppaFederation.Builders.Data.Domain;

/// <summary>A system-wide published release or the current editable draft.</summary>
public sealed class BusinessVocabularyVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Version { get; set; }
    public string Status { get; set; } = "Draft";
    public string VocabularyJson { get; set; } = "{}";
    public string CreatedByUserId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PublishedByUserId { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}

/// <summary>A tenant overlay over a specific system vocabulary release.</summary>
public sealed class TenantBusinessVocabularyVersion : BuilderEntity
{
    public int BaseSystemVersion { get; set; }
    public string Status { get; set; } = "Draft";
    public string VocabularyJson { get; set; } = "{}";
    public string? PublishedByUserId { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}
