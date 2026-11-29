using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Data.Domain;

/// <summary>Record event persisted atomically with its source record for asynchronous rule evaluation.</summary>
public sealed class BuilderRuleTriggerOutbox : BuilderEntity
{
    public Guid ObjectId { get; set; }
    public Guid RecordId { get; set; }
    public required string EventName { get; set; }
    public int RecordVersion { get; set; }
    public required string DataJson { get; set; }
    public string? ActorUserId { get; set; }
    public WorkflowActionStatus Status { get; set; } = WorkflowActionStatus.Pending;
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? LastError { get; set; }
}
