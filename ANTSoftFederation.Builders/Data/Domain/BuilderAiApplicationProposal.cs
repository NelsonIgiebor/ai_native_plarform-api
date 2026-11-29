namespace SorteFederation.Builders.Data.Domain;

/// <summary>Short-lived, tenant-owned application or workflow AI proposal awaiting explicit user acceptance.</summary>
public sealed class BuilderAiApplicationProposal : BuilderEntity
{
    public required string OwnerUserId { get; set; }
    public required string Purpose { get; set; }
    public Guid? ApplicationId { get; set; }
    public required string PromptSha256 { get; set; }
    public required string Provider { get; set; }
    public required string Model { get; set; }
    public required string ProposalJson { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTimeOffset ExpiresAt { get; set; }
    public Guid? AcceptedResourceId { get; set; }
}
