namespace SorteFederation.Builders.Data.Domain;

public sealed class BuilderNotificationPreference : BuilderEntity
{
    public required string RecipientId { get; set; }
    public bool InAppEnabled { get; set; } = true;
    public bool WorkflowTaskEnabled { get; set; } = true;
    public bool WorkflowReminderEnabled { get; set; } = true;
    public bool WorkflowTaskEmailEnabled { get; set; } = true;
}
