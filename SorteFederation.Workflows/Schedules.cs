using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using SorteFederation.Designer.Contracts;
using SorteFederation.Execution.Contracts;
using SorteFederation.Messaging;
using SorteFederation.Notifications;
using SorteFederation.Rules;

namespace SorteFederation.Workflows;

public sealed record SchedulePublishRequest(int ExpectedRevision,JsonElement Definition,Guid WorkspaceId=default,int SourceRevision=0);
public sealed record ScheduleStatus(Guid Id,int Revision,int AppliedRevision,bool Enabled,JsonElement Definition,
    string? ReconciliationError = null,DateTime? RetryAtUtc = null);
public sealed class ScheduleConflictException:Exception;

public sealed class ScheduleStore(IDbContextFactory<ExecutionDbContext> contexts,ILogger<ScheduleStore> logger)
{
    public async Task<int> SaveAsync(Guid tenant,Guid id,int expected,string cron,string zone,bool enabled,string taskType,string envelope,JsonElement definition,CancellationToken ct)
    {
        if(tenant==Guid.Empty||id==Guid.Empty||expected<0||expected==int.MaxValue)throw new ArgumentException("Invalid schedule context.");
        var normalizedCron=ValidateSchedule(tenant,id,expected+1,cron,zone,enabled,taskType,envelope,definition);
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.BeginTenantAsync(tenant,ct);
        db.Set<OutboxMessage>().Add(OutboxMessage.Create(tenant,"ScheduleChanged",new{id,revision=expected+1,enabled}));
        if(expected==0)
        {
            db.Schedules.Add(new(){TenantId=tenant,Id=id,Revision=1,Cron=normalizedCron,TimeZone=zone,Enabled=enabled,TaskType=taskType,Envelope=envelope,Definition=definition.GetRawText()});
            try{await db.SaveChangesAsync(ct);}
            catch(DbUpdateException ex)when(ex.InnerException is PostgresException{SqlState:PostgresErrorCodes.UniqueViolation}){throw new ScheduleConflictException();}
        }
        else if(await db.Schedules.Where(x=>x.Id==id&&x.Revision==expected).ExecuteUpdateAsync(s=>s
            .SetProperty(x=>x.Revision,expected+1).SetProperty(x=>x.Cron,normalizedCron).SetProperty(x=>x.TimeZone,zone).SetProperty(x=>x.Enabled,enabled)
            .SetProperty(x=>x.TaskType,taskType).SetProperty(x=>x.Envelope,envelope).SetProperty(x=>x.Definition,definition.GetRawText())
            .SetProperty(x=>x.ReconcileAttempts,0).SetProperty(x=>x.RetryAt,(DateTime?)null).SetProperty(x=>x.LastError,(string?)null)
            .SetProperty(x=>x.UpdatedAt,DateTime.UtcNow),ct)!=1)
                throw new ScheduleConflictException();
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return expected+1;
    }

    private static string ValidateSchedule(Guid tenant,Guid id,int revision,string cron,string zone,bool enabled,
        string taskType,string envelope,JsonElement definition)
    {
        var definitionErrors=DesignerDefinitionValidator.Validate("schedule",definition);
        if(definitionErrors.Length>0)throw new ArgumentException($"Invalid schedule definition: {definitionErrors[0]}");
        var normalizedCron=DesignerDefinitionValidator.NormalizeCron(cron);
        var definitionCron=DesignerDefinitionValidator.NormalizeCron(definition.GetProperty("cron").GetString()!);
        if(!string.Equals(normalizedCron,definitionCron,StringComparison.Ordinal))
            throw new ArgumentException("The persisted cron expression must match the designer definition.");
        if(!string.Equals(zone,definition.GetProperty("timeZone").GetString(),StringComparison.Ordinal) ||
            enabled!=definition.GetProperty("enabled").GetBoolean())
            throw new ArgumentException("The schedule time zone and enabled state must match the designer definition.");
        var definitionTask=definition.GetProperty("task").GetProperty("kind").GetString();
        if(taskType is not ("rules.evaluate" or "email.send" or "process.start") ||
            !string.Equals(definitionTask,taskType,StringComparison.Ordinal))
            throw new ArgumentException("The schedule task has no matching registered handler.");
        if(string.IsNullOrWhiteSpace(envelope)||envelope.Length>131072)
            throw new ArgumentException("Schedule task envelope is required and must not exceed 128 KB.");

        try
        {
            switch(taskType)
            {
                case "rules.evaluate":
                {
                    var job=JsonSerializer.Deserialize<RuleJobV1>(envelope)??throw new ArgumentException("Invalid rule schedule envelope.");
                    if(job.SchemaVersion!=1||job.TenantId!=tenant||job.UserId==Guid.Empty||job.ScheduleId!=id||job.ScheduleRevision!=revision||
                        string.IsNullOrWhiteSpace(job.CorrelationId)||job.CorrelationId.Length>200||job.Request is null||
                        new RuleEvaluator().Validate(job.Request) is not null)
                        throw new ArgumentException("Rule schedule envelope does not match this tenant and schedule revision.");
                    break;
                }
                case "email.send":
                {
                    var job=JsonSerializer.Deserialize<EmailJobV1>(envelope)??throw new ArgumentException("Invalid email schedule envelope.");
                    if(job.SchemaVersion!=1||job.TenantId!=tenant||job.UserId==Guid.Empty||job.ScheduleId!=id||job.ScheduleRevision!=revision||job.Message is null)
                        throw new ArgumentException("Email schedule envelope does not match this tenant and schedule revision.");
                    _=EmailRenderer.Render(job.Message);
                    break;
                }
                case "process.start":
                {
                    var job=JsonSerializer.Deserialize<ProcessJobV1>(envelope)??throw new ArgumentException("Invalid process schedule envelope.");
                    if(job.SchemaVersion!=1||job.TenantId!=tenant||job.UserId==Guid.Empty||job.ScheduleId!=id||job.ScheduleRevision!=revision||
                        job.Request is null||job.Request.DefinitionId==Guid.Empty||job.Request.DefinitionRevision<1||
                        job.Request.Input.ValueKind!=JsonValueKind.Object||job.Request.Input.GetRawText().Length>32768)
                        throw new ArgumentException("Process schedule envelope does not match this tenant and schedule revision.");
                    break;
                }
            }
        }
        catch(JsonException)
        {
            throw new ArgumentException("Schedule task envelope must be valid versioned JSON.");
        }
        return normalizedCron;
    }

    public async Task<ScheduleStatus?> GetAsync(Guid tenant,Guid id,CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);db.UseTenant(tenant);
        var row=await db.Schedules.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct);if(row is null)return null;
        using var json=JsonDocument.Parse(row.Definition);return new(row.Id,row.Revision,row.AppliedRevision,row.Enabled,json.RootElement.Clone(),row.LastError,row.RetryAt);
    }
    public static string RecurringId(Guid tenant,Guid id)=>$"sorte:{tenant:N}:schedule:{id:N}";
    public async Task<bool> ReconcileOneAsync(IRecurringJobManager manager,CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        // The internal reconciler deliberately crosses tenant filters. PostgreSQL row
        // locking is the one specialized SQL query; EF tracks and saves the result.
        var pending=await db.Schedules.FromSqlInterpolated($"SELECT * FROM execution.schedules WHERE revision<>applied_revision AND (retry_at IS NULL OR retry_at<={DateTime.UtcNow}) ORDER BY updated_at FOR UPDATE SKIP LOCKED LIMIT 1")
            .IgnoreQueryFilters().ToListAsync(ct);
        if(pending.Count==0)return false;
        var row=pending[0];db.UseTenant(row.TenantId);ct.ThrowIfCancellationRequested();var envelope=row.Envelope;
        try
        {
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
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception exception)
        {
            row.ReconcileAttempts=Math.Min(row.ReconcileAttempts+1,1000);
            row.RetryAt=DateTime.UtcNow.AddSeconds(Math.Min(900,5*Math.Pow(2,Math.Min(row.ReconcileAttempts-1,7))));
            row.LastError="Schedule registration failed; it will be retried. Correct the schedule if the problem persists.";
            row.UpdatedAt=DateTime.UtcNow;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            logger.LogError(exception,"Could not reconcile schedule {ScheduleId} for tenant {TenantId}; retrying after {RetryAtUtc}.",row.Id,row.TenantId,row.RetryAt);
            return true;
        }
        row.AppliedRevision=row.Revision;
        row.ReconcileAttempts=0;row.RetryAt=null;row.LastError=null;row.UpdatedAt=DateTime.UtcNow;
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
            catch(Exception exception){logger.LogError(exception,"Schedule reconciliation failed; persisted schedules will be retried.");}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}
