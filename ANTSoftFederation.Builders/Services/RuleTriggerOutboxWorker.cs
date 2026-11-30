using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Services;

/// <summary>Reliably evaluates rules for record events committed to the runtime outbox.</summary>
public sealed class RuleTriggerOutboxWorker(
    IServiceScopeFactory scopes,
    ILogger<RuleTriggerOutboxWorker> logger) : BackgroundService
{
    private static readonly TimeSpan LeaseRenewalInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Guid[] tenantIds = [];
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var metadata = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
                    tenantIds = await metadata.Applications.IgnoreQueryFilters().AsNoTracking()
                        .Select(app => app.TenantId).Distinct().ToArrayAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception exception) { logger.LogError(exception, "Rule trigger outbox cycle failed."); }

                if (stoppingToken.IsCancellationRequested) break;

                foreach (var tenantId in tenantIds)
                {
                    try
                    {
                        // Use a fresh scoped factory and its dependencies for each tenant.
                        await using var scope = scopes.CreateAsyncScope();
                        var runtimeFactory = scope.ServiceProvider.GetRequiredService<TenantRuntimeContextFactory>();
                        await ProcessTenantAsync(tenantId, runtimeFactory, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                    catch (Exception exception)
                    {
                        logger.LogError(exception,
                            "Rule trigger processing failed for tenant {TenantId}; continuing with other tenants.", tenantId);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task ProcessTenantAsync(Guid tenantId, TenantRuntimeContextFactory runtimeFactory,
        CancellationToken token)
    {
        await using var runtime = await runtimeFactory.CreateForWorkerAsync(tenantId, token);
        var now = DateTimeOffset.UtcNow;
        var staleBefore = now.AddMinutes(-5);
        var strategy = runtime.Database.CreateExecutionStrategy();
        var claimed = await strategy.ExecuteAsync(async () =>
        {
            runtime.ChangeTracker.Clear();
            await using var transaction = await runtime.Database.BeginTransactionAsync(token);
            var rows = await runtime.RuleTriggerOutbox.FromSqlInterpolated($"""
                SELECT * FROM builders_runtime."RuleTriggerOutbox"
                WHERE "TenantId" = {tenantId} AND (
                    ("Status" = {(int)WorkflowActionStatus.Pending} AND ("RetryAt" IS NULL OR "RetryAt" <= {now})) OR
                    ("Status" = {(int)WorkflowActionStatus.Processing} AND "LeaseAt" <= {staleBefore}))
                ORDER BY "CreatedAt"
                LIMIT 20 FOR UPDATE SKIP LOCKED
                """).Where(row => row.TenantId == tenantId).ToListAsync(token);

            foreach (var row in rows)
            {
                row.Status = WorkflowActionStatus.Processing;
                row.LeaseId = Guid.CreateVersion7();
                row.LeaseAt = now;
                row.Attempts++;
                row.LastError = null;
                row.UpdatedAt = now;
            }
            if (rows.Count > 0) await runtime.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return rows.Select(row => new ClaimedRuleTrigger(row.Id, row.LeaseId!.Value, row.TenantId,
                row.ObjectId, row.RecordId, row.EventName, row.RecordVersion, row.DataJson,
                row.ActorUserId, row.Attempts)).ToArray();
        });

        var leases = claimed.Select(item => StartLeaseRenewal(runtimeFactory, item, token)).ToArray();
        try
        {
            for (var index = 0; index < claimed.Length; index++)
            {
                var item = claimed[index];
                var workToken = leases[index].Work.Token;
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<RuleDefinitionService>()
                        .ProcessTriggerOutboxAsync(new BuilderRuleTriggerOutbox
                        {
                            Id = item.Id,
                            TenantId = item.TenantId,
                            ObjectId = item.ObjectId,
                            RecordId = item.RecordId,
                            EventName = item.EventName,
                            RecordVersion = item.RecordVersion,
                            DataJson = item.DataJson,
                            ActorUserId = item.ActorUserId
                        }, workToken);
                    await CompleteAsync(runtime, item, workToken);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (OperationCanceledException) when (leases[index].Work.IsCancellationRequested)
                {
                    logger.LogInformation("Stopped rule trigger event {EventId} because its processing lease could not be renewed.", item.Id);
                }
                catch (Exception exception)
                {
                    try
                    {
                        await FailOrRetryAsync(runtime, item, exception, workToken);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception retryException)
                    {
                        logger.LogError(retryException,
                            "Could not persist retry state for rule trigger event {EventId} in tenant {TenantId}; its lease will expire and allow recovery.",
                            item.Id, tenantId);
                    }
                    logger.LogError(exception, "Rule trigger event {EventId} for tenant {TenantId} failed on attempt {Attempt}.",
                        item.Id, tenantId, item.Attempts);
                }
                finally { await leases[index].StopAsync(); }
            }
        }
        finally { await StopLeaseRenewalsAsync(leases); }
    }

    private LeaseRenewal StartLeaseRenewal(TenantRuntimeContextFactory factory, ClaimedRuleTrigger item,
        CancellationToken stoppingToken)
    {
        var work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var heartbeatStop = new CancellationTokenSource();
        return new(work, heartbeatStop,
            MaintainLeaseAsync(factory, item, heartbeatStop.Token, work));
    }

    private async Task MaintainLeaseAsync(TenantRuntimeContextFactory factory, ClaimedRuleTrigger item,
        CancellationToken heartbeatToken, CancellationTokenSource work)
    {
        using var timer = new PeriodicTimer(LeaseRenewalInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(heartbeatToken))
            {
                await using var runtime = await factory.CreateForWorkerAsync(item.TenantId, heartbeatToken);
                var renewed = await runtime.RuleTriggerOutbox.Where(row => row.Id == item.Id &&
                        row.TenantId == item.TenantId && row.Status == WorkflowActionStatus.Processing &&
                        row.LeaseId == item.LeaseId)
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.LeaseAt, DateTimeOffset.UtcNow), heartbeatToken);
                if (renewed == 1) continue;

                logger.LogWarning("Lost the lease for rule trigger event {EventId} in tenant {TenantId}.",
                    item.Id, item.TenantId);
                work.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) when (heartbeatToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not renew the lease for rule trigger event {EventId}; cancelling its work.", item.Id);
            work.Cancel();
        }
    }

    private static async Task StopLeaseRenewalsAsync(IReadOnlyList<LeaseRenewal> leases) =>
        await Task.WhenAll(leases.Select(lease => lease.StopAsync()));

    private static async Task CompleteAsync(TenantRuntimeDbContext runtime, ClaimedRuleTrigger item,
        CancellationToken token)
    {
        var row = await runtime.RuleTriggerOutbox.SingleOrDefaultAsync(value => value.Id == item.Id &&
            value.TenantId == item.TenantId && value.LeaseId == item.LeaseId &&
            value.Status == WorkflowActionStatus.Processing, token);
        if (row is null) return;
        row.Status = WorkflowActionStatus.Completed;
        row.ProcessedAt = DateTimeOffset.UtcNow;
        row.LeaseId = null;
        row.LeaseAt = null;
        row.RetryAt = null;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await runtime.SaveChangesAsync(token);
    }

    private static async Task FailOrRetryAsync(TenantRuntimeDbContext runtime, ClaimedRuleTrigger item,
        Exception exception, CancellationToken token)
    {
        runtime.ChangeTracker.Clear();
        var row = await runtime.RuleTriggerOutbox.SingleOrDefaultAsync(value => value.Id == item.Id &&
            value.TenantId == item.TenantId && value.LeaseId == item.LeaseId &&
            value.Status == WorkflowActionStatus.Processing, token);
        if (row is null) return;
        var now = DateTimeOffset.UtcNow;
        row.Status = item.Attempts >= 8 ? WorkflowActionStatus.Failed : WorkflowActionStatus.Pending;
        row.LastError = exception.Message.Length <= 4000 ? exception.Message : exception.Message[..4000];
        row.RetryAt = row.Status == WorkflowActionStatus.Pending
            ? now.AddSeconds(Math.Min(300, 2 << Math.Min(item.Attempts - 1, 7)))
            : null;
        row.LeaseId = null;
        row.LeaseAt = null;
        row.UpdatedAt = now;
        await runtime.SaveChangesAsync(token);
    }

    private sealed record ClaimedRuleTrigger(Guid Id, Guid LeaseId, Guid TenantId, Guid ObjectId,
        Guid RecordId, string EventName, int RecordVersion, string DataJson, string? ActorUserId, int Attempts);

    private sealed class LeaseRenewal(CancellationTokenSource work, CancellationTokenSource heartbeatStop,
        Task heartbeat)
    {
        private int _stopped;
        public CancellationTokenSource Work { get; } = work;

        public async Task StopAsync()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
            heartbeatStop.Cancel();
            try { await heartbeat; }
            finally
            {
                heartbeatStop.Dispose();
                work.Dispose();
            }
        }
    }
}
