using System.Text.Json;
using System.Text.Json.Serialization;

namespace SorteFederation.Messaging;
 
public sealed record RealtimeEvent
{
    public int SchemaVersion { get; init; } = 1;
    [JsonRequired] public Guid EventId { get; init; } = Guid.CreateVersion7();
    [JsonRequired] public Guid TenantId { get; init; }
    public string EventName { get; init; } = string.Empty;
    public string? Message { get; init; }
    public string? UserId { get; init; }
    public bool UserFacing { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public JsonElement? Data { get; init; }
}
