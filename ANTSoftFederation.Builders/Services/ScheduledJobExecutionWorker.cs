using Microsoft.EntityFrameworkCore;
using SorteFederation.Builders.Data;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Shared.Contracts;

namespace SorteFederation.Builders.Services;

/// <summary>
/// Executes one-time schedules from the durable Builder database. Recurring schedules
/// remain owned by Hangfire; database row claims prevent multiple Builder replicas from
/// dispatching the same one-time occurrence concurrently.
/// </summary>
public sealed class ScheduledJobExecutionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ScheduledJobExecutionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LeaseRenewInterval = TimeSpan.FromMinutes(1);
    private const int BatchSize = 25;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        do
        {
            try
            {
                await DispatchDueJobsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not claim due one-time Builder schedules; retrying on the next poll.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task DispatchDueJobsAsync(CancellationToken stoppingToken)
    {
        var claimed = await ClaimDueJobsAsync(stoppingToken);
        foreach (var job in claimed)
        {
            try
            {
                await DispatchWithLeaseRenewalAsync(job, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Leave the lease in place. Another replica will recover the occurrence
                // after LeaseDuration if this failure interrupted durable completion.
                logger.LogError(exception,
                    "One-time scheduled action {ActionType} failed before its durable outcome was recorded for job {JobId} in tenant {TenantId}.",
                    job.ActionType, job.JobId, job.TenantId);
            }
        }
    }

    private async Task<IReadOnlyList<BuilderScheduledJobMessage>> ClaimDueJobsAsync(CancellationToken token)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
        var now = DateTimeOffset.UtcNow;
        var reclaimBefore = now - LeaseDuration;
        var strategy = db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var jobs = await db.ScheduledJobs.FromSqlInterpolated($"""
                SELECT * FROM builders."ScheduledJobs"
                WHERE "Enabled" = TRUE
                  AND LOWER("ScheduleType") = 'once'
                  AND "RunAt" IS NOT NULL
                  AND "RunAt" <= {now}
                  AND "LastRunAt" IS NULL
                  AND ("ExecutionLeaseAt" IS NULL OR "ExecutionLeaseAt" <= {reclaimBefore})
                ORDER BY "RunAt", "Id"
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
                .ToListAsync(token);

            foreach (var job in jobs)
            {
                job.ExecutionLeaseId = Guid.CreateVersion7();
                job.ExecutionLeaseAt = now;
                job.UpdatedAt = now;
                job.Version++;
            }

            if (jobs.Count > 0)
                await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);

            return (IReadOnlyList<BuilderScheduledJobMessage>)jobs.Select(job => new BuilderScheduledJobMessage(
                job.Id, job.TenantId, job.ApplicationId, job.Key, job.Schedule,
                job.ActionType, job.ActionJson, job.Enabled, job.ExecutionLeaseId)).ToArray();
        });
    }

    private async Task DispatchWithLeaseRenewalAsync(BuilderScheduledJobMessage job, CancellationToken stoppingToken)
    {
        if (job.ExecutionLeaseId is not Guid leaseId)
            throw new InvalidOperationException("A claimed one-time schedule must have a lease identifier.");

        await using var scope = scopeFactory.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IScheduledJobActionDispatcher>();
        using var dispatchCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var dispatch = dispatcher.DispatchAsync(job, dispatchCancellation.Token);

        while (!dispatch.IsCompleted)
        {
            var renewal = Task.Delay(LeaseRenewInterval, stoppingToken);
            if (await Task.WhenAny(dispatch, renewal) == dispatch)
                break;

            if (!await RenewLeaseAsync(job.TenantId, job.JobId, leaseId, stoppingToken))
            {
                dispatchCancellation.Cancel();
                throw new InvalidOperationException("The one-time schedule execution lease was lost before completion.");
            }
        }

        await dispatch;
    }

    private async Task<bool> RenewLeaseAsync(Guid tenantId, Guid jobId, Guid leaseId, CancellationToken token)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
        var now = DateTimeOffset.UtcNow;
        var updated = await db.ScheduledJobs
            .Where(job => job.Id == jobId && job.TenantId == tenantId && job.Enabled &&
                job.ExecutionLeaseId == leaseId && job.LastRunAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(job => job.ExecutionLeaseAt, now), token);
        return updated == 1;
    }
}
