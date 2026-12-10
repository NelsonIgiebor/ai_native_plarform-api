using System.Text.Json;
using System.Text.Json.Serialization;

namespace UppaFederation.Messaging;
 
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

/// <summary>Count-only tenant metrics sent from Builder to Portal. Values are signed deltas.</summary>
public sealed record BuilderTenantMetricsDelta(
    int ApplicationsTotal,
    int ApplicationsActive,
    int ApplicationsPassive,
    int ApplicationsPublished,
    int ApplicationsDraft,
    int ApplicationsArchived,
    int UsersTotal,
    int UsersActive,
    int UsersInactive);
