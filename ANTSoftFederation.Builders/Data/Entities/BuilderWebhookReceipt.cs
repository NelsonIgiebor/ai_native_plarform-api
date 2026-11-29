namespace SorteFederation.Builders.Data.Domain;

/// <summary>Durable idempotency receipt for a signed inbound integration delivery.</summary>
public sealed class BuilderWebhookReceipt : BuilderEntity
{
    public Guid ConnectorId { get; set; }
    public required string DeliveryId { get; set; }
    public required string BodySha256 { get; set; }
    public Guid RecordId { get; set; }
}
