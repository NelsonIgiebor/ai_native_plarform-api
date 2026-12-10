namespace UppaFederation.ANTApplications.DataDbContext;

/// <summary>Low sensitivity Builder counts projected from count-only integration events.</summary>
public sealed class BuilderTenantMetricsProjection
{
    public Guid TenantId { get; set; }
    public int ApplicationsTotal { get; set; }
    public int ApplicationsActive { get; set; }
    public int ApplicationsPassive { get; set; }
    public int ApplicationsPublished { get; set; }
    public int ApplicationsDraft { get; set; }
    public int ApplicationsArchived { get; set; }
    public int UsersTotal { get; set; }
    public int UsersActive { get; set; }
    public int UsersInactive { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class BuilderTenantMetricsEventReceipt
{
    public Guid EventId { get; set; }
    public Guid TenantId { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}
