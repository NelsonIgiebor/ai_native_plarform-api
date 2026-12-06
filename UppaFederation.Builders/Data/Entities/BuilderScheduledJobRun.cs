namespace UppaFederation.Builders.Data.Domain;

public sealed class BuilderScheduledJobRun : BuilderEntity
{
    public Guid JobId { get; set; }
    public Guid ApplicationId { get; set; }
    public required string TenantName { get; set; }
    public required string ApplicationName { get; set; }
    public required string JobName { get; set; }
    public required string ActionType { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int AttemptCount { get; set; }
    public string? ErrorSummary { get; set; }
}
