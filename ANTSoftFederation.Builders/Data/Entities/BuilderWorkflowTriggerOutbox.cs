using SorteFederation.Builders.Data.Enums;
using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Data.Domain;

/// <summary>Record-trigger event committed atomically with its source record.</summary>
public sealed class BuilderWorkflowTriggerOutbox : BuilderEntity
{
    public Guid WorkflowId { get; set; }
    public Guid ObjectId { get; set; }
    public Guid RecordId { get; set; }
    public required string EventName { get; set; }
    public int RecordVersion { get; set; }
    public required string DataJson { get; set; }
    /// <summary>Published workflow definition matched when the record event was committed.</summary>
    public string? WorkflowDefinitionJson { get; set; }
    public string? ActorUserId { get; set; }
    public WorkflowActionStatus Status { get; set; } = WorkflowActionStatus.Pending;
    public Guid? LeaseId { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? LastError { get; set; }
}
