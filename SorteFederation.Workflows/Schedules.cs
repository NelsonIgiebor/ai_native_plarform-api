using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using SorteFederation.Messaging;

namespace SorteFederation.Workflows;

public sealed record SchedulePublishRequest(int ExpectedRevision,JsonElement Definition,Guid WorkspaceId=default,int SourceRevision=0);
public sealed record ScheduleStatus(Guid Id,int Revision,int AppliedRevision,bool Enabled,JsonElement Definition);
public sealed class ScheduleConflictException:Exception;

public sealed class ScheduleStore(IDbContextFactory<ExecutionDbContext> contexts)
{
    public async Task<int> SaveAsync(Guid tenant,Guid id,int expected,string cron,string zone,bool enabled,string taskType,string envelope,JsonElement definition,CancellationToken ct)
    {
        if(tenant==Guid.Empty||id==Guid.Empty||expected<0||expected==int.MaxValue)throw new ArgumentException("Invalid schedule context.");
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.BeginTenantAsync(tenant,ct);
        db.Set<OutboxMessage>().Add(OutboxMessage.Create(tenant,"ScheduleChanged",new{id,revision=expected+1,enabled}));
        if(expected==0)
        {
            db.Schedules.Add(new(){TenantId=tenant,Id=id,Revision=1,Cron=cron,TimeZone=zone,Enabled=enabled,TaskType=taskType,Envelope=envelope,Definition=definition.GetRawText()});
            try{await db.SaveChangesAsync(ct);}
            catch(DbUpdateException ex)when(ex.InnerException is PostgresException{SqlState:PostgresErrorCodes.UniqueViolation}){throw new ScheduleConflictException();}
        }
        else if(await db.Schedules.Where(x=>x.Id==id&&x.Revision==expected).ExecuteUpdateAsync(s=>s
            .SetProperty(x=>x.Revision,expected+1).SetProperty(x=>x.Cron,cron).SetProperty(x=>x.TimeZone,zone).SetProperty(x=>x.Enabled,enabled)
            .SetProperty(x=>x.TaskType,taskType).SetProperty(x=>x.Envelope,envelope).SetProperty(x=>x.Definition,definition.GetRawText()).SetProperty(x=>x.UpdatedAt,DateTime.UtcNow),ct)!=1)
                throw new ScheduleConflictException();
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return expected+1;
    }
    public async Task<ScheduleStatus?> GetAsync(Guid tenant,Guid id,CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);db.UseTenant(tenant);
        var row=await db.Schedules.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct);if(row is null)return null;
        using var json=JsonDocument.Parse(row.Definition);return new(row.Id,row.Revision,row.AppliedRevision,row.Enabled,json.RootElement.Clone());
    }
    public static string RecurringId(Guid tenant,Guid id)=>$"sorte:{tenant:N}:schedule:{id:N}";
    public async Task<bool> ReconcileOneAsync(IRecurringJobManager manager,CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        // The internal reconciler deliberately crosses tenant filters. PostgreSQL row
        // locking is the one specialized SQL query; EF tracks and saves the result.
        var pending=await db.Schedules.FromSqlRaw("SELECT * FROM execution.schedules WHERE revision<>applied_revision ORDER BY updated_at FOR UPDATE SKIP LOCKED LIMIT 1")
            .IgnoreQueryFilters().ToListAsync(ct);
        if(pending.Count==0)return false;
        var row=pending[0];ct.ThrowIfCancellationRequested();var envelope=row.Envelope;
        if(row.Enabled)
        {
            var job=row.TaskType switch{
                "rules.evaluate"=>Job.FromExpression<RuleWorkflowJob>(job=>job.EvaluateV1(envelope,null!,CancellationToken.None)),
                "email.send"=>Job.FromExpression<EmailWorkflowJob>(job=>job.SendV1(envelope,null!,CancellationToken.None)),
                "process.start"=>Job.FromExpression<ProcessWorkflowJob>(job=>job.StartV1(envelope,null!,CancellationToken.None)),
                _=>throw new InvalidOperationException("Unregistered schedule task.")};
            manager.AddOrUpdate(RecurringId(row.TenantId,row.Id),job,row.Cron,new RecurringJobOptions{TimeZone=TimeZoneInfo.FindSystemTimeZoneById(row.TimeZone),MisfireHandling=MisfireHandlingMode.Ignorable});
        }
        else manager.RemoveIfExists(RecurringId(row.TenantId,row.Id));
        row.AppliedRevision=row.Revision;
        db.Set<OutboxMessage>().Add(OutboxMessage.Create(row.TenantId,"SchedulePublished",new{row.Id,row.Revision,row.Enabled}));
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
}
public sealed class ScheduleReconciler(ScheduleStore store,IRecurringJobManager manager,ILogger<ScheduleReconciler> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2));
        do{
            try{for(var i=0;i<100&&await store.ReconcileOneAsync(manager,stoppingToken);i++){}}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogError("Schedule reconciliation failed; persisted schedules will be retried.");}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}
