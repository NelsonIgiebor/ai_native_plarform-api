using System.Security.Cryptography;
using System.Text;
using Cronos;
using Hangfire;
using UppaFederation.Builders.Data;
using UppaFederation.Builders.Data.Domain;
using UppaFederation.Shared.Contracts;

namespace UppaFederation.Builders.Services;

public sealed class ScheduledJobRegistrationService(
    IRecurringJobManager recurringJobs,
    IBackgroundJobClient backgroundJobs,
    ILogger<ScheduledJobRegistrationService> logger)
{
    public async Task RegisterAsync(BuilderDbContext db, BuilderScheduledJob job, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!job.Enabled)
        {
            await RemoveAsync(db, job, token);
            return;
        }

        if (string.Equals(job.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
        {
            if (job.RunAt is null)
                throw new InvalidOperationException("A one-time schedule must have a run time.");
            if (job.LastRunAt is not null)
                throw new InvalidOperationException("A completed one-time schedule cannot be enabled again. Create a new schedule.");

            // Clean up a legacy Hangfire registration when an existing one-time job is
            // touched after the database-backed scheduler is deployed.
            if (job.SchedulerJobId is { Length: > 0 } legacyId)
                backgroundJobs.Delete(legacyId);
            job.SchedulerJobId = null;
            job.NextRunAt = job.RunAt;
        }
        else
        {
            var cron = ToHangfireCron(job.Schedule);
            if (!ScheduledJobTimeZones.TryGet(job.TimeZoneId, out var timeZone))
                throw new ArgumentException("Choose a valid time zone.", nameof(job.TimeZoneId));

            var recurringId = RecurringId(job);
            if (job.SchedulerJobId is not null && job.SchedulerJobId != recurringId)
                recurringJobs.RemoveIfExists(job.SchedulerJobId);
            recurringJobs.AddOrUpdate<ScheduledJobExecutor>(recurringId,
                executor => executor.ExecuteAsync(job.Id), cron,
                new RecurringJobOptions { TimeZone = timeZone });
            job.SchedulerJobId = recurringId;
            job.NextRunAt = CronExpression.Parse(job.Schedule, CronFormat.IncludeSeconds)
                .GetNextOccurrence(DateTimeOffset.UtcNow, timeZone);
        }

        job.UpdatedAt = DateTimeOffset.UtcNow;
        job.Version++;
        await db.SaveChangesAsync(token);
    }

    public async Task RemoveAsync(BuilderDbContext db, BuilderScheduledJob job, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (job.SchedulerJobId is { Length: > 0 } id)
        {
            if (string.Equals(job.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
                backgroundJobs.Delete(id);
            else recurringJobs.RemoveIfExists(id);
            logger.LogInformation("Removed scheduler registration for Builder job {JobId}.", job.Id);
        }
        job.SchedulerJobId = null;
        job.NextRunAt = null;
        job.ExecutionLeaseId = null;
        job.ExecutionLeaseAt = null;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        job.Version++;
        await db.SaveChangesAsync(token);
    }

    /// <summary>
    /// Persist the disabled state before contacting Hangfire. If Hangfire is
    /// temporarily unavailable, the executor will still skip this job and the
    /// retained scheduler id lets startup reconciliation retry the cleanup.
    /// </summary>
    public async Task<bool> DisableAsync(BuilderDbContext db, BuilderScheduledJob job, CancellationToken token)
    {
        var schedulerId = job.SchedulerJobId;
        var disabledAt = DateTimeOffset.UtcNow;
        var updated = await db.ScheduledJobs
            .Where(x => x.Id == job.Id && x.TenantId == job.TenantId && x.ApplicationId == job.ApplicationId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Enabled, false)
                .SetProperty(x => x.NextRunAt, (DateTimeOffset?)null)
                .SetProperty(x => x.ExecutionLeaseId, (Guid?)null)
                .SetProperty(x => x.ExecutionLeaseAt, (DateTimeOffset?)null)
                .SetProperty(x => x.UpdatedAt, disabledAt)
                .SetProperty(x => x.Version, x => x.Version + 1), token);
        if (updated != 1)
            throw new InvalidOperationException("The scheduled job changed while it was being disabled. Refresh the list and try again.");

        job.Enabled = false;
        job.NextRunAt = null;
        job.ExecutionLeaseId = null;
        job.ExecutionLeaseAt = null;
        job.UpdatedAt = disabledAt;
        job.Version++;

        if (string.IsNullOrWhiteSpace(schedulerId)) return true;

        try
        {
            RemoveRegistration(job, schedulerId);

            var cleanedAt = DateTimeOffset.UtcNow;
            await db.ScheduledJobs
                .Where(x => x.Id == job.Id && x.TenantId == job.TenantId && x.ApplicationId == job.ApplicationId &&
                    x.SchedulerJobId == schedulerId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.SchedulerJobId, (string?)null)
                    .SetProperty(x => x.UpdatedAt, cleanedAt)
                    .SetProperty(x => x.Version, x => x.Version + 1), token);
            job.SchedulerJobId = null;
            job.UpdatedAt = cleanedAt;
            job.Version++;
            return true;
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            logger.LogWarning(exception,
                "Scheduled job {JobId} is disabled in the database, but scheduler cleanup is pending.", job.Id);
            return false;
        }
    }

    private void RemoveRegistration(BuilderScheduledJob job, string? schedulerId = null)
    {
        schedulerId ??= job.SchedulerJobId;
        if (string.IsNullOrWhiteSpace(schedulerId)) return;
        if (string.Equals(job.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
            backgroundJobs.Delete(schedulerId);
        else
            recurringJobs.RemoveIfExists(schedulerId);
        logger.LogInformation("Removed scheduler registration for Builder job {JobId}.", job.Id);
    }

    public async Task ReconcileAsync(BuilderDbContext db, BuilderScheduledJob job, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!job.Enabled)
        {
            if (job.SchedulerJobId is not null)
                await RemoveAsync(db, job, token);
            return;
        }

        // One-time jobs are claimed directly from the database. Clear any registration
        // left by an older version and restore their visible due time idempotently.
        if (string.Equals(job.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
        {
            var changed = false;
            if (job.SchedulerJobId is { Length: > 0 } legacyId)
            {
                backgroundJobs.Delete(legacyId);
                job.SchedulerJobId = null;
                changed = true;
            }
            var nextRunAt = job.LastRunAt is null ? job.RunAt : null;
            if (job.NextRunAt != nextRunAt)
            {
                job.NextRunAt = nextRunAt;
                changed = true;
            }
            if (changed)
            {
                job.UpdatedAt = DateTimeOffset.UtcNow;
                job.Version++;
                await db.SaveChangesAsync(token);
            }
            return;
        }

        var cron = ToHangfireCron(job.Schedule);
        if (!ScheduledJobTimeZones.TryGet(job.TimeZoneId, out var timeZone))
            throw new ArgumentException("Choose a valid time zone.", nameof(job.TimeZoneId));

        var recurringId = RecurringId(job);
        if (job.SchedulerJobId is { Length: > 0 } previousId && previousId != recurringId)
            recurringJobs.RemoveIfExists(previousId);

        // AddOrUpdate is idempotent for this deterministic ID and recreates a missing
        // recurring registration without adding another independent schedule.
        recurringJobs.AddOrUpdate<ScheduledJobExecutor>(recurringId,
            executor => executor.ExecuteAsync(job.Id), cron,
            new RecurringJobOptions { TimeZone = timeZone });

        if (job.SchedulerJobId == recurringId)
            return;

        job.SchedulerJobId = recurringId;
        job.NextRunAt = CronExpression.Parse(job.Schedule, CronFormat.IncludeSeconds)
            .GetNextOccurrence(DateTimeOffset.UtcNow, timeZone);
        job.UpdatedAt = DateTimeOffset.UtcNow;
        job.Version++;
        await db.SaveChangesAsync(token);
    }

    public static string ToHangfireCron(string expression)
    {
        var fields = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 6 || fields[0] != "0")
            throw new ArgumentException("Recurring schedules use six cron fields and must run at second 0.", nameof(expression));
        _ = CronExpression.Parse(expression, CronFormat.IncludeSeconds);
        var cron = string.Join(' ', fields.Skip(1));
        _ = CronExpression.Parse(cron, CronFormat.Standard);
        return cron;
    }

    private static string RecurringId(BuilderScheduledJob job)
    {
        var signature = string.Join('\n', job.TenantId.ToString("N"), job.Id.ToString("N"), job.Schedule,
            job.TimeZoneId, job.ActionType, job.ActionJson);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)))[..16].ToLowerInvariant();
        return $"builder:{job.TenantId:N}:{job.Id:N}:{digest}";
    }
}

public static class ScheduledJobTimeZones
{
    public static bool TryGet(string? timeZoneId, out TimeZoneInfo timeZone)
    {
        timeZone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Length > 100) return false;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return true;
        }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }
}

public sealed class ScheduledJobExecutor(
    IServiceScopeFactory scopeFactory,
    IScheduledJobActionDispatcher dispatcher)
{
    public async Task ExecuteAsync(Guid jobId)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
        var job = await db.ScheduledJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == jobId);
        if (job is null || !job.Enabled) return;
        if (string.Equals(job.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
        {
            // Legacy Hangfire one-time jobs may still be queued when the database
            // scheduler is introduced. The database worker owns these occurrences.
            return;
        }
        await dispatcher.DispatchAsync(new BuilderScheduledJobMessage(job.Id, job.TenantId,
            job.ApplicationId, job.Key, job.Schedule, job.ActionType, job.ActionJson, job.Enabled));
    }
}

public sealed class ScheduledJobRegistrationReconciler(
    IServiceScopeFactory scopeFactory,
    ILogger<ScheduledJobRegistrationReconciler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
                var registration = scope.ServiceProvider.GetRequiredService<ScheduledJobRegistrationService>();
                var jobs = await db.ScheduledJobs.Where(job => job.Enabled).ToListAsync(stoppingToken);
                foreach (var job in jobs)
                {
                    try { await registration.ReconcileAsync(db, job, stoppingToken); }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                    catch (Exception exception)
                    {
                        logger.LogError(exception, "Could not register scheduled Builder job {JobId}; it will be retried.", job.Id);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not reconcile Builder scheduled jobs; retrying on the next interval.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
