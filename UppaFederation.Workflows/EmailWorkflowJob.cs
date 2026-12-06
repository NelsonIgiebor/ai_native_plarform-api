using System.Text.Json;
using Hangfire;
using Hangfire.Server;
using Npgsql; 
using Microsoft.EntityFrameworkCore;
using UppaFederation.Messaging;
using UppaFederation.Notifications;
using UppaFederation.Execution.Contracts;

namespace UppaFederation.Workflows;

public sealed class EmailDeliveryStore(IDbContextFactory<ExecutionDbContext> contexts)
{
    public async Task<bool> ActivityIsCurrentAsync(Guid tenant, string dispatch, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct); await using var tx = await db.BeginTenantAsync(tenant, ct);
        var activity = await db.ProcessDispatches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dispatch && x.TenantId == tenant, ct);
        return activity is not null && await db.Processes.AnyAsync(x => x.Id == activity.ProcessId && x.State == "WaitingActivity" && x.NodeId == activity.NodeId, ct);
    }
    public async Task<bool> ClaimAsync(Guid tenant, string dispatch, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct); db.UseTenant(tenant);
        db.EmailDeliveries.Add(new() { TenantId = tenant, DispatchId = dispatch });
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return false; }
    }
    public async Task<string?> StateAsync(Guid tenant, string dispatch, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct); db.UseTenant(tenant);
        return await db.EmailDeliveries.AsNoTracking().Where(x => x.DispatchId == dispatch).Select(x => x.State).SingleOrDefaultAsync(ct);
    }
    public async Task MarkAsync(Guid tenant, string dispatch, string state, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct); await using var tx = await db.BeginTenantAsync(tenant, ct);
        var changed = await db.EmailDeliveries.Where(x => x.DispatchId == dispatch && x.State == "Sending").ExecuteUpdateAsync(s => s.SetProperty(x => x.State, state).SetProperty(x => x.UpdatedAt, DateTime.UtcNow), ct);
        if (changed > 0) db.Set<OutboxMessage>().Add(OutboxMessage.Create(tenant, "EmailDeliveryChanged", new { dispatchId = dispatch, state }));
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
}

public sealed class EmailWorkflowJob(IEmailSender sender, EmailDeliveryStore deliveries, JobStorage storage)
{
    [Queue("workflows")]
    [AutomaticRetry(Attempts = 0)]
    public async Task SendV1(string json, PerformContext context, CancellationToken ct)
    {
        var job = JsonSerializer.Deserialize<EmailJobV1>(json) ?? throw new InvalidOperationException("Invalid email envelope.");
        if (job.SchemaVersion != 1 || job.TenantId == Guid.Empty || job.UserId == Guid.Empty) throw new InvalidOperationException("Missing email tenant context.");
        var email = EmailRenderer.Render(job.Message);
        using var connection = storage.GetConnection(); IDisposable? overlap = null;
        try { if (job.ScheduleId is { } schedule) overlap = connection!.AcquireDistributedLock($"schedule-run:{job.TenantId:N}:{schedule:N}", TimeSpan.Zero); }
        catch (Hangfire.Storage.DistributedLockTimeoutException) { Result(context, "SkippedOverlap"); return; }
        using var heldLock = overlap;
        var dispatch = job.DispatchId ?? context.BackgroundJob.Id;
        if (dispatch.Length is < 1 or > 180 || dispatch.Any(c => !char.IsAsciiLetterOrDigit(c) && c != ':' && c != '-' && c != '_')) throw new InvalidOperationException("Invalid email dispatch identity.");
        IDisposable dispatchLock;
        try { dispatchLock = connection.AcquireDistributedLock($"email-dispatch:{job.TenantId:N}:{dispatch}", TimeSpan.Zero); }
        catch (Hangfire.Storage.DistributedLockTimeoutException) { Result(context, "AlreadyExecuting"); return; }
        using var heldDispatchLock = dispatchLock;
        if (job.DispatchId is not null && !await deliveries.ActivityIsCurrentAsync(job.TenantId, dispatch, ct))
        {
            if (await deliveries.ClaimAsync(job.TenantId, dispatch, ct)) await deliveries.MarkAsync(job.TenantId, dispatch, "Cancelled", ct);
            Result(context, "Cancelled"); return;
        }
        if (!await deliveries.ClaimAsync(job.TenantId, dispatch, ct))
        {
            var state = await deliveries.StateAsync(job.TenantId, dispatch, ct);
            if (state == "Sending") { await deliveries.MarkAsync(job.TenantId, dispatch, "Ambiguous", ct); state = "Ambiguous"; }
            Result(context, state ?? "Ambiguous"); return;
        }
        try
        {
            await sender.SendAsync(job.Message.GetRecipients(), email, $"{job.TenantId:N}:{dispatch}", ct);
            await deliveries.MarkAsync(job.TenantId, dispatch, "Submitted", ct);
            Result(context, "Submitted");
        }
        catch (Exception)
        {
            // SMTP cannot prove whether the remote accepted a message after a lost reply.
            // Persist ambiguity and require an explicit new dispatch rather than auto-resend.
            using var persist = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await deliveries.MarkAsync(job.TenantId, dispatch, "Ambiguous", persist.Token);
            Result(context, "Ambiguous");
        }
    }
    private static void Result(PerformContext context, string state) => context.SetJobParameter("ResultV1",
        JsonSerializer.Serialize(new RuleResultV1(state == "Submitted", JsonSerializer.SerializeToElement(new { deliveryState = state }), null)));
}
