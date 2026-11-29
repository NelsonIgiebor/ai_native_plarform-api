using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Data.Domain;

public sealed class BuilderWorkflowInstance : BuilderEntity
{
    public Guid WorkflowId { get; set; }
    public Guid RecordId { get; set; }
    /// <summary>Workflow definition captured when this instance started; later designer edits do not alter this run.</summary>
    public string? WorkflowDefinitionJson { get; set; }
    /// <summary>Deduplicates record-event starts across queue redelivery, including already-completed instances.</summary>
    public Guid? TriggerEventId { get; set; }
    /// <summary>Immutable record data associated with a record-created/updated trigger event.</summary>
    public string? TriggerDataJson { get; set; }
    /// <summary>Durable graph join arrivals and fork execution metadata for parallel graph tokens.</summary>
    public string ExecutionStateJson { get; set; } = "{}";
    public WorkflowInstanceStatus Status { get; set; } = WorkflowInstanceStatus.Running;
    public string CurrentState { get; set; } = "Start";
    public DateTimeOffset? NextWakeAt { get; set; }
    public string? LastError { get; set; }
    public int RecoveryAttempts { get; set; }
    public ICollection<BuilderWorkflowTask> Tasks { get; set; } = [];
}
