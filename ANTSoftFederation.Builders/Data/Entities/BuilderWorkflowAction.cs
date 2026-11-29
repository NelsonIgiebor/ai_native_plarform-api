using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Data.Domain;

/// <summary>Durable, tenant-scoped outbox item for a side-effecting workflow graph node.</summary>
public sealed class BuilderWorkflowAction : BuilderEntity
{
    public Guid WorkflowInstanceId { get; set; }
    public required string NodeId { get; set; }
    public required string NodeType { get; set; }
    public required string PayloadJson { get; set; }
    /// <summary>Serialized graph token context needed to resume this side-effect branch.</summary>
    public string? ExecutionContextJson { get; set; }
    public WorkflowActionStatus Status { get; set; } = WorkflowActionStatus.Pending;
    public Guid? LeaseId { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? LastError { get; set; }
}
