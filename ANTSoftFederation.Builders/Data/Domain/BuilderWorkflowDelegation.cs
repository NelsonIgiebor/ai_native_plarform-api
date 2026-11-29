namespace SorteFederation.Builders.Data.Domain;

/// <summary>A time-bounded substitution from one application user to another for workflow tasks.</summary>
public sealed class BuilderWorkflowDelegation : BuilderEntity
{
    public Guid ApplicationId { get; set; }
    public Guid? DelegatorUserId { get; set; }
    public string? DelegatorRole { get; set; }
    public Guid DelegateUserId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public string? Reason { get; set; }
    public bool IsActive { get; set; } = true;
}
