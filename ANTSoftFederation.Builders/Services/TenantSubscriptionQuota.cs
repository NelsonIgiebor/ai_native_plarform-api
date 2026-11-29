using Microsoft.EntityFrameworkCore;
using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Services;

/// <summary>Authoritative subscription limits for tenant hosted deployments and users.</summary>
internal static class TenantSubscriptionQuota
{
    private const int FreeHostedApplicationLimit = 1;

    /// <summary>
    /// Must be called inside a transaction. Locking the tenant row serializes publish/activate
    /// decisions for a workspace so two concurrent requests cannot consume the same slot.
    /// </summary>
    public static async Task EnsureCanHostApplication(BuilderDbContext db, Guid tenantId, Guid applicationId, CancellationToken token,
        bool bypassLimits = false)
    {
        if (bypassLimits) return;
        var lockedTenantId = await db.Database.SqlQuery<Guid>(
                $"SELECT \"TenantId\" AS \"Value\" FROM builders.\"Tenant\" WHERE \"TenantId\" = {tenantId} FOR UPDATE")
            .SingleOrDefaultAsync(token);
        if (lockedTenantId == Guid.Empty)
            throw new InvalidOperationException("The workspace is unavailable. Refresh and try again.");
        var tenant = await db.Tenants.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.TenantId == tenantId, token);
        if (tenant is null || tenant.RecordState != RecordState.Active)
            throw new InvalidOperationException("The workspace is unavailable. Refresh and try again.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var hasPaidSubscription = tenant.HasActiveSubscription && tenant.SubscriptionStartsOn <= today &&
            tenant.SubscriptionEndsOn >= today && tenant.SubscriptionMaxApplications > 0;
        var limit = hasPaidSubscription ? tenant.SubscriptionMaxApplications : FreeHostedApplicationLimit;

        var hostedApps = await db.Applications.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Id != applicationId &&
                x.Status == DefinitionStatus.Published && x.RecordState == RecordState.Active)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(token);

        if (hostedApps.Count >= limit)
        {
            var occupied = hostedApps[0];
            throw new HostedApplicationLimitException(limit, occupied.Id, occupied.Name);
        }
    }

    public static async Task<(int MaxUsers, bool HasPaidSubscription)> GetSubscriptionLimits(
        BuilderDbContext db, Guid tenantId, CancellationToken token)
    {
        var tenant = await db.Tenants.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.RecordState == RecordState.Active, token);
        if (tenant is null)
            throw new InvalidOperationException("The workspace is unavailable. Refresh and try again.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var paid = tenant.HasActiveSubscription && tenant.SubscriptionStartsOn <= today &&
            tenant.SubscriptionEndsOn >= today && tenant.SubscriptionMaxApplications > 0 && tenant.SubscriptionMaxUsers > 0;
        if (paid) return (tenant.SubscriptionMaxUsers, true);

        // Free workspaces may create multiple drafts and host one app. User provisioning
        // stays subscription-governed until the Free collaborator allowance is defined.
        throw new InvalidOperationException("An active subscription is required to add workspace users.");
    }

    public static async Task EnsureCanCreateUser(BuilderDbContext db, Guid tenantId, CancellationToken token,
        bool bypassLimits = false)
    {
        if (bypassLimits) return;
        var (maxUsers, _) = await GetSubscriptionLimits(db, tenantId, token);
        var count = await db.ApplicationUsers.IgnoreQueryFilters().CountAsync(x =>
            x.TenantId == tenantId && x.IsActive && x.RecordState == RecordState.Active, token);
        if (count >= maxUsers)
            throw new InvalidOperationException($"The tenant has reached its user limit ({maxUsers}). Upgrade or renew the subscription to add another user.");
    }
}

internal sealed class HostedApplicationLimitException(int limit, Guid occupiedApplicationId, string occupiedApplicationName)
    : InvalidOperationException($"hosted_app_limit_reached: Your plan allows {limit} active hosted application(s). Deactivate '{occupiedApplicationName}' or upgrade your plan.")
{
    public int Limit { get; } = limit;
    public Guid OccupiedApplicationId { get; } = occupiedApplicationId;
    public string OccupiedApplicationName { get; } = occupiedApplicationName;
}
