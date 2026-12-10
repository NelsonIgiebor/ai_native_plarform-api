using System.Text.Json;

namespace UppaFederation.Portal.Services;

public sealed class BuilderTenantMetricsProjectionHandler(UppaPortalDbContext db, ILogger<BuilderTenantMetricsProjectionHandler> logger) : IRealtimeEventHandler
{
    private const string EventName = "builder.tenant-metrics.delta.v1";

    public async Task HandleAsync(RealtimeEvent message, CancellationToken cancellationToken)
    {
        if (!string.Equals(message.EventName, EventName, StringComparison.Ordinal) || message.TenantId == Guid.Empty || message.Data is not { } data)
            return;

        BuilderTenantMetricsDelta? delta;
        try { delta = data.Deserialize<BuilderTenantMetricsDelta>(new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Ignoring malformed Builder metrics event {EventId}.", message.EventId);
            return;
        }
        if (delta is null || new[] { delta.ApplicationsTotal, delta.ApplicationsActive, delta.ApplicationsPassive,
                delta.ApplicationsPublished, delta.ApplicationsDraft, delta.ApplicationsArchived,
                delta.UsersTotal, delta.UsersActive, delta.UsersInactive }.Any(value => Math.Abs((long)value) > 100_000))
        {
            logger.LogWarning("Ignoring invalid Builder metrics event {EventId}.", message.EventId);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var accepted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "BuilderTenantMetricsEventReceipts" ("EventId", "TenantId", "ProcessedAt")
            VALUES ({message.EventId}, {message.TenantId}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("EventId") DO NOTHING
            """, cancellationToken);
        if (accepted == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return;
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "BuilderTenantMetricsProjections" (
                "TenantId", "ApplicationsTotal", "ApplicationsActive", "ApplicationsPassive",
                "ApplicationsPublished", "ApplicationsDraft", "ApplicationsArchived",
                "UsersTotal", "UsersActive", "UsersInactive", "UpdatedAt")
            VALUES ({message.TenantId}, {delta.ApplicationsTotal}, {delta.ApplicationsActive}, {delta.ApplicationsPassive},
                {delta.ApplicationsPublished}, {delta.ApplicationsDraft}, {delta.ApplicationsArchived},
                {delta.UsersTotal}, {delta.UsersActive}, {delta.UsersInactive}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("TenantId") DO UPDATE SET
                "ApplicationsTotal" = GREATEST(0, "BuilderTenantMetricsProjections"."ApplicationsTotal" + EXCLUDED."ApplicationsTotal"),
                "ApplicationsActive" = GREATEST(0, "BuilderTenantMetricsProjections"."ApplicationsActive" + EXCLUDED."ApplicationsActive"),
                "ApplicationsPassive" = GREATEST(0, "BuilderTenantMetricsProjections"."ApplicationsPassive" + EXCLUDED."ApplicationsPassive"),
                "ApplicationsPublished" = GREATEST(0, "BuilderTenantMetricsProjections"."ApplicationsPublished" + EXCLUDED."ApplicationsPublished"),
                "ApplicationsDraft" = GREATEST(0, "BuilderTenantMetricsProjections"."ApplicationsDraft" + EXCLUDED."ApplicationsDraft"),
                "ApplicationsArchived" = GREATEST(0, "BuilderTenantMetricsProjections"."ApplicationsArchived" + EXCLUDED."ApplicationsArchived"),
                "UsersTotal" = GREATEST(0, "BuilderTenantMetricsProjections"."UsersTotal" + EXCLUDED."UsersTotal"),
                "UsersActive" = GREATEST(0, "BuilderTenantMetricsProjections"."UsersActive" + EXCLUDED."UsersActive"),
                "UsersInactive" = GREATEST(0, "BuilderTenantMetricsProjections"."UsersInactive" + EXCLUDED."UsersInactive"),
                "UpdatedAt" = EXCLUDED."UpdatedAt"
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
