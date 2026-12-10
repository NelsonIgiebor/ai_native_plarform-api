 
namespace UppaFederation.Builders.Services;

/// <summary>Mirrors Portal's company identity into the Builder tenant directory.</summary>
public sealed class PortalCompanyTenantSyncHandler(BuilderDbContext db, ILogger<PortalCompanyTenantSyncHandler> logger) : IRealtimeEventHandler
{
    /// <summary>
    /// Synchronizes a realtime Portal company or tenant subscription event into the Builder tenant directory.
    /// </summary>
    /// <param name="message">The realtime event to process.</param>
    /// <param name="cancellationToken">A token that cancels the asynchronous operation.</param>
    /// <returns>A task that represents the asynchronous synchronization operation.</returns>
    public async Task HandleAsync(RealtimeEvent message, CancellationToken cancellationToken)
    {
        if (message.EventName == RabbitMQTopics.TenantSubscriptionChanged)
        {
            await SyncSubscriptionAsync(message, cancellationToken);
            return;
        }
        if (message.EventName is not (RabbitMQTopics.CompanyCreated or RabbitMQTopics.CompanyUpdated or RabbitMQTopics.CompanyDeleted)) return;

        var companyId = ReadCompanyId(message.Data);
        var name = ReadName(message.Data);
        if (companyId is null || companyId == Guid.Empty || message.TenantId != companyId.Value ||
            (message.EventName != RabbitMQTopics.CompanyDeleted && string.IsNullOrWhiteSpace(name)))
        {
            logger.LogWarning("Ignoring invalid Portal company event {EventId} ({EventName}); the company ID must match the event tenant ID.", message.EventId, message.EventName);
            return;
        }

        var tenant = await db.Tenants.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.TenantId == companyId.Value, cancellationToken);
        if (tenant is null)
        {
            tenant = new Tenant { TenantId = companyId.Value, Name = name ?? string.Empty };
            db.Tenants.Add(tenant);
        }

        if (message.EventName == RabbitMQTopics.CompanyDeleted)
            tenant.RecordState = RecordState.Passive;
        else
        {
            tenant.Name = name!.Trim();
            tenant.RecordState = RecordState.Active;
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Synchronized Portal company {CompanyId} ({EventName}) into Builder tenant directory.", companyId.Value, message.EventName);
    }

    /// <summary>
    /// Synchronizes a tenant's subscription state and limits from a real-time event.
    /// </summary>
    /// <remarks>Invalid events are ignored without changing tenant data.</remarks>
    /// <param name="message">The real-time event containing the tenant subscription data.</param>
    /// <param name="cancellationToken">A token that cancels the synchronization operation.</param>
    /// <returns>A task that represents the asynchronous synchronization operation.</returns>
    private async Task SyncSubscriptionAsync(RealtimeEvent message, CancellationToken cancellationToken)
    {
        if (message.Data is not JsonElement data || data.ValueKind != JsonValueKind.Object ||
            !TryGuid(data, "tenantId", out var tenantId) || tenantId == Guid.Empty || tenantId != message.TenantId ||
            !data.TryGetProperty("hasActiveSubscription", out var activeValue) ||
            activeValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !data.TryGetProperty("maxApplications", out var appsValue) || !appsValue.TryGetInt32(out var maxApps) ||
            !data.TryGetProperty("maxUsers", out var usersValue) || !usersValue.TryGetInt32(out var maxUsers))
        {
            logger.LogWarning("Ignoring invalid tenant subscription event {EventId}.", message.EventId);
            return;
        }

        var tenant = await db.Tenants.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.TenantId == tenantId, cancellationToken);
        if (tenant is null)
        {
            tenant = new Tenant
            {
                TenantId = tenantId,
                Name = data.TryGetProperty("tenantName", out var nameValue) && nameValue.ValueKind == JsonValueKind.String
                    ? nameValue.GetString() ?? string.Empty : string.Empty,
                RecordState = RecordState.Active
            };
            db.Tenants.Add(tenant);
        }
        tenant.HasActiveSubscription = activeValue.GetBoolean();
        tenant.SubscriptionMaxApplications = maxApps;
        tenant.SubscriptionMaxUsers = maxUsers;
        tenant.SubscriptionStartsOn = data.TryGetProperty("startsOn", out var startsValue) && startsValue.ValueKind == JsonValueKind.String &&
            DateOnly.TryParse(startsValue.GetString(), out var startsOn) ? startsOn : null;
        tenant.SubscriptionEndsOn = data.TryGetProperty("endsOn", out var endsValue) && endsValue.ValueKind == JsonValueKind.String &&
            DateOnly.TryParse(endsValue.GetString(), out var endsOn) ? endsOn : null;
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Synchronized subscription limits for tenant {TenantId}.", tenantId);
    }

    /// <summary>
    /// Attempts to retrieve and parse a named JSON property as a GUID.
    /// </summary>
    /// <param name="data">The JSON element containing the property.</param>
    /// <param name="name">The name of the property to retrieve.</param>
    /// <param name="value">The parsed GUID when successful; otherwise, Guid.Empty.</param>
    /// <returns>true when the property exists, is a string, and contains a valid GUID; otherwise, false.</returns>
    private static bool TryGuid(JsonElement data, string name, out Guid value)
    {
        value = Guid.Empty;
        return data.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out value);
    }

    /// <summary>
    /// Reads the company identifier from JSON data.
    /// </summary>
    /// <param name="data">The JSON data containing a company identifier.</param>
    /// <returns>The parsed company identifier, or <see langword="null"/> when the value is missing or invalid.</returns>
    private static Guid? ReadCompanyId(JsonElement? data)
    {
        if (data is not JsonElement value || value.ValueKind != JsonValueKind.Object) return null;
        if (!value.TryGetProperty("companyId", out var id) && !value.TryGetProperty("CompanyId", out id)) return null;
        return id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var companyId) ? companyId : null;
    }

    /// <summary>
    /// Reads the name property from a JSON object.
    /// </summary>
    /// <remarks>Property lookup first checks "name", then "Name".</remarks>
    /// <param name="data">The JSON element from which to read the name.</param>
    /// <returns>The string value of the name property using the lower-case or upper-case key; otherwise, null.</returns>
    private static string? ReadName(JsonElement? data)
    {
        if (data is not JsonElement value || value.ValueKind != JsonValueKind.Object) return null;
        if (!value.TryGetProperty("name", out var name) && !value.TryGetProperty("Name", out name)) return null;
        return name.ValueKind == JsonValueKind.String ? name.GetString() : null;
    }
}
