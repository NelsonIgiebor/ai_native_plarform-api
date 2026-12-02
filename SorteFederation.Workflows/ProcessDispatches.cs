using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SorteFederation.Workflows;

public sealed class ProcessDispatch
{
    public string Id{get;set;}="";
    public Guid TenantId{get;set;}
    public Guid ProcessId{get;set;}
    public string NodeId{get;set;}="";
    public string Envelope{get;set;}="";
    public string TaskType{get;set;}="email.send";
    public string State{get;set;}="Pending";
    public string? JobId{get;set;}
    public DateTime UpdatedAt{get;set;}=DateTime.UtcNow;
}
public sealed class ProcessDispatcher(IDbContextFactory<ExecutionDbContext> contexts,IBackgroundJobClient jobs,JobStorage storage,EmailDeliveryStore deliveries,ProcessEngine engine,IConfiguration config,IHttpClientFactory clients,ILogger<ProcessDispatcher> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try{for(var i=0;i<20&&await DispatchAsync(stoppingToken);i++){}}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception exception){logger.LogError(exception,"Process activity reconciliation deferred; durable activity remains queued.");}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
    private async Task<bool> DispatchAsync(CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);
        // The dispatcher is the only cross-tenant reader of this private queue. Once
        // it claims a row, bind all subsequent ORM queries to that row's tenant.
        var rows=await db.ProcessDispatches.FromSqlInterpolated($"SELECT * FROM execution.process_dispatches WHERE (state IN ('Pending','Enqueued') AND updated_at<={DateTime.UtcNow.AddSeconds(-2)}) OR (state='Executing' AND updated_at<={DateTime.UtcNow.AddSeconds(-30)}) ORDER BY updated_at FOR UPDATE SKIP LOCKED LIMIT 1")
            .IgnoreQueryFilters().ToListAsync(ct);
        if(rows.Count==0)return false;var row=rows[0];
        db.UseTenant(row.TenantId);
        if(row.TaskType=="integrations.invoke")
        {
            if(row.State=="Executing")
            {
                await engine.ResumeEmailAsync(row.TenantId,row.ProcessId,row.NodeId,"Ambiguous",ct);row.State="Completed";
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
            }
            if(!config.GetValue("Workflows:IntegrationExecutionEnabled",false)){row.UpdatedAt=DateTime.UtcNow.AddMinutes(1);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;}
            if(!await deliveries.ActivityIsCurrentAsync(row.TenantId,row.Id,ct)){row.State="Completed";await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;}
            var credential=config.GetSection($"Workflows:Tenants:{row.TenantId:D}:IntegrationCredential");
            if(credential["Username"] is not {Length:>0} username||credential["Password"] is not {Length:>0} password||
                !Uri.TryCreate(config["Integrations:Address"],UriKind.Absolute,out var address)||address.Scheme!="https")
            {row.UpdatedAt=DateTime.UtcNow.AddMinutes(1);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;}
            row.State="Executing";row.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            var outcome="Ambiguous";
            try
            {
                var input=System.Text.Json.JsonSerializer.Deserialize<ProcessIntegrationRequest>(row.Envelope)!;
                using var request=new HttpRequestMessage(HttpMethod.Post,address.GetLeftPart(UriPartial.Authority)+$"/api/v1/integrations/{Uri.EscapeDataString(input.ConnectorId)}/{Uri.EscapeDataString(input.OperationId)}/invoke");
                request.Headers.Authorization=new("Basic",Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(username+":"+password)));
                request.Headers.Add("Idempotency-Key",Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{row.TenantId:N}:{row.Id}"))));
                request.Content=System.Net.Http.Json.JsonContent.Create(new{parameters=input.Parameters});
                using var response=await clients.CreateClient("process-integrations").SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
                if(response.IsSuccessStatusCode)outcome="Submitted";
                else logger.LogWarning("Integration activity returned a non-success result for process {ProcessId}, node {NodeId}, tenant {TenantId}; response status {StatusCode}. The process will fail safely without replaying the side effect.",row.ProcessId,row.NodeId,row.TenantId,(int)response.StatusCode);
            }
            catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException)
            {
                logger.LogWarning(ex,"Integration activity outcome is uncertain for process {ProcessId}, node {NodeId}, tenant {TenantId}; the side effect will not be replayed automatically.",row.ProcessId,row.NodeId,row.TenantId);
            }
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await engine.ResumeEmailAsync(row.TenantId,row.ProcessId,row.NodeId,outcome,deadline.Token);
            await using var completion=await contexts.CreateDbContextAsync(deadline.Token);
            completion.UseTenant(row.TenantId);
            await completion.ProcessDispatches.Where(x=>x.Id==row.Id&&x.State=="Executing").ExecuteUpdateAsync(s=>s.SetProperty(x=>x.State,"Completed").SetProperty(x=>x.UpdatedAt,DateTime.UtcNow),deadline.Token);
            return true;
        }
        if(row.State=="Pending")
        {
            if(!config.GetValue("Notifications:Enabled",false)){row.UpdatedAt=DateTime.UtcNow.AddMinutes(1);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;}
            var envelope=row.Envelope;
            row.JobId=jobs.Create(Job.FromExpression<EmailWorkflowJob>(job=>job.SendV1(envelope,null!,CancellationToken.None)),new EnqueuedState("workflows"));row.State="Enqueued";
            // A crash before this commit may enqueue twice. The process dispatch ID,
            // rather than Hangfire's job ID, is the durable email deduplication key.
        }
        else
        {
            var state=await deliveries.StateAsync(row.TenantId,row.Id,ct);
            if(state is null or "Sending")
            {
                using var connection=storage.GetConnection();
                if(row.JobId is {} id&&connection.GetJobData(id)?.State=="Failed")
                {
                    if(state=="Sending")await deliveries.MarkAsync(row.TenantId,row.Id,"Ambiguous",ct);
                    state="Ambiguous";
                }
            }
            if(state is "Submitted" or "Ambiguous" or "Cancelled")
            {await engine.ResumeEmailAsync(row.TenantId,row.ProcessId,row.NodeId,state,ct);row.State="Completed";}
        }
        row.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
}
