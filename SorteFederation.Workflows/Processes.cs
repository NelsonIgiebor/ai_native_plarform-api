using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SorteFederation.Designer.Contracts;
using SorteFederation.Execution.Contracts;
using SorteFederation.Messaging;
using SorteFederation.Notifications;
using SorteFederation.Rules;

namespace SorteFederation.Workflows;

public sealed class DesignerPublication
{
    public Guid TenantId {get;set;}
    public string Kind {get;set;}="";
    public Guid Id {get;set;}
    public int Revision {get;set;}
    public Guid WorkspaceId {get;set;}
    public Guid PublishedBy {get;set;}
    public DateTime PublishedAt {get;set;}=DateTime.UtcNow;
    public string Definition {get;set;}="{}";
}
public sealed class ProcessInstance
{
    public Guid TenantId {get;set;}
    public Guid Id {get;set;}
    public Guid DefinitionId {get;set;}
    public int DefinitionRevision {get;set;}
    public Guid StartedBy {get;set;}
    public int Revision {get;set;}=1;
    public string State {get;set;}="Running";
    public string NodeId {get;set;}="";
    public string Input {get;set;}="{}";
    public string History {get;set;}="[]";
    public DateTime UpdatedAt {get;set;}=DateTime.UtcNow;
}
public sealed class ProcessFailure(int status,string message):Exception(message) {public int Status {get;}=status;}
public sealed record ApprovalPrincipals(Guid UserId,Guid[] Groups,Guid[] Roles);
public sealed record ProcessStart(Guid DefinitionId,int DefinitionRevision,JsonElement Input);
public sealed record ProcessDecision(int ExpectedRevision,string Decision,string? Comment);
public sealed record ProcessIntegrationRequest(string ConnectorId,string OperationId,JsonElement Parameters);
public sealed record ProcessJobV1(int SchemaVersion,Guid TenantId,Guid UserId,ProcessStart Request,Guid ScheduleId,int ScheduleRevision);

public sealed class ProcessWorkflowJob(ProcessEngine engine,Hangfire.JobStorage storage)
{
    [Hangfire.Queue("workflows")]
    [Hangfire.AutomaticRetry(Attempts=3,DelaysInSeconds=new[]{5,15,30})]
    public async Task StartV1(string json,Hangfire.Server.PerformContext context,CancellationToken ct)
    {
        var job=JsonSerializer.Deserialize<ProcessJobV1>(json)??throw new InvalidOperationException("Invalid process envelope.");
        if(job.SchemaVersion!=1||job.TenantId==Guid.Empty||job.UserId==Guid.Empty||job.ScheduleId==Guid.Empty)throw new InvalidOperationException("Invalid process context.");
        using var connection=storage.GetConnection();
        IDisposable overlap;
        try{overlap=connection.AcquireDistributedLock($"schedule-run:{job.TenantId:N}:{job.ScheduleId:N}",TimeSpan.Zero);}
        catch(Hangfire.Storage.DistributedLockTimeoutException){return;}
        using var held=overlap;
        var hash=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{job.TenantId:N}:{context.BackgroundJob.Id}"));
        var instance=await engine.StartAsync(job.TenantId,job.UserId,new Guid(hash.AsSpan(0,16)),job.Request,ct);
        context.SetJobParameter("ResultV1",JsonSerializer.Serialize(new RuleResultV1(true,JsonSerializer.SerializeToElement(new{processId=instance.Id,instance.State}),null)));
    }
}

public sealed class ProcessEngine(IDbContextFactory<ExecutionDbContext> contexts,RuleEvaluator rules)
{
    public void ValidateDefinition(JsonElement definition)
    {
        if(DesignerDefinitionValidator.Validate("process",definition).Length>0)throw new ProcessFailure(422,"Invalid process definition.");
        foreach(var node in definition.GetProperty("nodes").EnumerateArray())
        {
            var kind=node.GetProperty("kind").GetString();
            if(kind=="action"&&node.GetProperty("task").GetProperty("kind").GetString() is not("rules.evaluate" or "email.send" or "integrations.invoke"))
                throw new ProcessFailure(422,"Process action handler is not registered.");
            if(kind=="condition"||kind=="action"&&node.GetProperty("task").GetProperty("kind").GetString()=="rules.evaluate")
            {
                JsonElement expression;
                if(kind=="condition")expression=node.GetProperty("condition");
                else if(!node.GetProperty("task").GetProperty("parameters").TryGetProperty("expression",out expression))throw new ProcessFailure(422,"Rule action requires an expression.");
                if(rules.Validate(new(1,expression,Empty,Empty)) is not null)throw new ProcessFailure(422,"Invalid process rule.");
            }
        }
    }
    public static bool RequiresEmail(JsonElement graph)=>graph.GetProperty("nodes").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="action"&&x.GetProperty("task").GetProperty("kind").GetString()=="email.send");
    public static bool RequiresIntegrations(JsonElement graph)=>graph.GetProperty("nodes").EnumerateArray().Any(x=>x.GetProperty("kind").GetString()=="action"&&x.GetProperty("task").GetProperty("kind").GetString()=="integrations.invoke");
    private static JsonElement Empty=>JsonSerializer.SerializeToElement(new{});
    public async Task<ProcessInstance> StartAsync(Guid tenant,Guid actor,Guid id,ProcessStart request,CancellationToken ct)
    {
        if(id==Guid.Empty||request.DefinitionId==Guid.Empty||request.DefinitionRevision<1||request.Input.ValueKind!=JsonValueKind.Object||request.Input.GetRawText().Length>32768)
            throw new ProcessFailure(400,"Invalid process request.");
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.BeginTenantAsync(tenant,ct);
        var existing=await db.Processes.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(existing is not null)
        {
            if(existing.StartedBy!=actor||existing.DefinitionId!=request.DefinitionId||existing.DefinitionRevision!=request.DefinitionRevision||!JsonNode.DeepEquals(JsonNode.Parse(existing.Input),JsonNode.Parse(request.Input.GetRawText())))
                throw new ProcessFailure(409,"Process ID is already used by another request.");
            return existing;
        }
        var publication=await DefinitionAsync(db,request.DefinitionId,request.DefinitionRevision,ct);
        using var graph=JsonDocument.Parse(publication.Definition);
        var row=new ProcessInstance{TenantId=tenant,Id=id,DefinitionId=request.DefinitionId,DefinitionRevision=request.DefinitionRevision,StartedBy=actor,Input=request.Input.GetRawText(),NodeId=graph.RootElement.GetProperty("nodes").EnumerateArray().Single(x=>x.GetProperty("kind").GetString()=="start").GetProperty("id").GetString()!};
        await AdvanceAsync(db,row,graph.RootElement,actor,ct);db.Processes.Add(row);Changed(db,row,actor);
        try{await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return row;}
        catch(DbUpdateException ex)when(ex.InnerException is Npgsql.PostgresException{SqlState:"23505"}){throw new ProcessFailure(409,"Process ID already exists. Reload the instance.");}
    }
    public async Task<ProcessInstance> ReadAsync(Guid tenant,Guid actor,Guid id,bool manager,ApprovalPrincipals principals,CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.BeginTenantAsync(tenant,ct);
        var row=await db.Processes.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct)??throw new ProcessFailure(404,"Process not found.");
        if(!manager&&row.StartedBy!=actor)
        {
            var publication=await DefinitionAsync(db,row.DefinitionId,row.DefinitionRevision,ct);using var graph=JsonDocument.Parse(publication.Definition);
            if(row.State!="WaitingApproval"||!CanApprove(Node(graph.RootElement,row.NodeId),principals))throw new ProcessFailure(404,"Process not found.");
        }
        return row;
    }
    public async Task<ProcessInstance> DecideAsync(Guid tenant,Guid actor,Guid id,ProcessDecision request,ApprovalPrincipals principals,bool manager,CancellationToken ct)
    {
        if(request.Decision is not("approved" or "rejected" or "cancelled")||request.ExpectedRevision<1||request.Comment?.Length>2000)throw new ProcessFailure(400,"Invalid process decision.");
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.BeginTenantAsync(tenant,ct);
        var row=await db.Processes.SingleOrDefaultAsync(x=>x.Id==id,ct)??throw new ProcessFailure(404,"Process not found.");
        if(row.Revision!=request.ExpectedRevision||row.State is "Completed" or "Cancelled" or "Failed")throw new ProcessFailure(409,"Process state changed. Reload before deciding.");
        var publication=await DefinitionAsync(db,row.DefinitionId,row.DefinitionRevision,ct);using var graph=JsonDocument.Parse(publication.Definition);
        if(request.Decision=="cancelled")
        {
            if(!manager&&row.StartedBy!=actor)throw new ProcessFailure(403,"Only the initiator or a workflow administrator can cancel.");
            row.State="Cancelled";
        }
        else
        {
            if(row.State!="WaitingApproval"||!CanApprove(Node(graph.RootElement,row.NodeId),principals))throw new ProcessFailure(403,"Caller is not an assigned approver.");
            // One assigned approver decides this node. Group/role membership is freshly resolved by Identity.
            History(row,actor,request.Decision,request.Comment);row.NodeId=Next(graph.RootElement,row.NodeId,request.Decision);row.State="Running";
            await AdvanceAsync(db,row,graph.RootElement,actor,ct);
        }
        if(request.Decision=="cancelled")History(row,actor,"cancelled",request.Comment);
        row.Revision++;row.UpdatedAt=DateTime.UtcNow;Changed(db,row,actor);
        try{await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return row;}
        catch(DbUpdateConcurrencyException){throw new ProcessFailure(409,"Another decision won. Reload the instance.");}
    }
    private static async Task<DesignerPublication> DefinitionAsync(ExecutionDbContext db,Guid id,int revision,CancellationToken ct)=>
        await db.Publications.AsNoTracking().SingleOrDefaultAsync(x=>x.Kind=="process"&&x.Id==id&&x.Revision==revision,ct)??throw new ProcessFailure(404,"Published process not found.");
    private async Task AdvanceAsync(ExecutionDbContext db,ProcessInstance row,JsonElement graph,Guid actor,CancellationToken ct)
    {
        using var input=JsonDocument.Parse(row.Input);
        for(var budget=0;budget<256;budget++)
        {
            ct.ThrowIfCancellationRequested();var node=Node(graph,row.NodeId);var kind=node.GetProperty("kind").GetString();
            History(row,actor,"entered",null);
            if(kind=="end"){row.State="Completed";return;}
            if(kind=="approval"){row.State="WaitingApproval";return;}
            if(kind=="action"&&node.GetProperty("task").GetProperty("kind").GetString()=="integrations.invoke")
            {
                var request=node.GetProperty("task").GetProperty("parameters").Deserialize<ProcessIntegrationRequest>(new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new ProcessFailure(422,"Invalid process integration parameters.");
                static bool Valid(string? id)=>id is {Length:>0 and <=64}&&id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_');
                if(!Valid(request.ConnectorId)||!Valid(request.OperationId)||request.Parameters.ValueKind!=JsonValueKind.Object||request.Parameters.GetRawText().Length>32768)throw new ProcessFailure(422,"Invalid process integration parameters.");
                db.ProcessDispatches.Add(new(){Id=$"process:{row.Id:N}:{row.NodeId}:{row.Revision}",TenantId=row.TenantId,ProcessId=row.Id,NodeId=row.NodeId,TaskType="integrations.invoke",Envelope=JsonSerializer.Serialize(request)});
                row.State="WaitingActivity";return;
            }
            if(kind=="action"&&node.GetProperty("task").GetProperty("kind").GetString()=="email.send")
            {
                var message=node.GetProperty("task").GetProperty("parameters").Deserialize<EmailRequestV1>(new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new ProcessFailure(422,"Invalid process email parameters.");
                var template=await db.Publications.AsNoTracking().SingleOrDefaultAsync(x=>x.Kind=="email"&&x.Id==message.TemplateId&&x.Revision==message.TemplateRevision,ct)??throw new ProcessFailure(422,"Process email requires a published template revision.");
                using var json=JsonDocument.Parse(template.Definition);message=message with{Template=json.RootElement.Clone()};
                try{EmailRenderer.Render(message);}catch(ArgumentException){throw new ProcessFailure(422,"Invalid process email parameters.");}
                var dispatch=$"process:{row.Id:N}:{row.NodeId}:{row.Revision}";
                db.ProcessDispatches.Add(new(){Id=dispatch,TenantId=row.TenantId,ProcessId=row.Id,NodeId=row.NodeId,Envelope=JsonSerializer.Serialize(new EmailJobV1(1,row.TenantId,row.StartedBy,message,DispatchId:dispatch))});
                row.State="WaitingActivity";return;
            }
            var outcome="next";
            if(kind is "condition" or "action")
            {
                var expression=kind=="condition"?node.GetProperty("condition"):node.GetProperty("task").GetProperty("parameters").GetProperty("expression");
                var result=rules.Evaluate(new(1,expression,Empty,input.RootElement),row.StartedBy,row.TenantId,ct);
                if(!result.Succeeded){row.State="Failed";History(row,actor,"rule_failed",null);return;}
                if(kind=="condition")
                {
                    if(result.Value?.ValueKind is not(JsonValueKind.True or JsonValueKind.False)){row.State="Failed";History(row,actor,"condition_not_boolean",null);return;}
                    outcome=result.Value.Value.GetBoolean()?"true":"false";
                }
            }
            row.NodeId=Next(graph,row.NodeId,outcome);
        }
        row.State="Failed";History(row,actor,"step_budget_exceeded",null);
    }
    internal async Task ResumeEmailAsync(Guid tenant,Guid process,string node,string deliveryState,CancellationToken ct)
    {
        await using var db=await contexts.CreateDbContextAsync(ct);await using var tx=await db.BeginTenantAsync(tenant,ct);
        var rows=await db.Processes.FromSqlInterpolated($"SELECT * FROM execution.process_instances WHERE tenant_id={tenant} AND id={process} FOR UPDATE").ToListAsync(ct);
        var row=rows.SingleOrDefault();if(row is null||row.State!="WaitingActivity"||row.NodeId!=node)return;
        var publication=await DefinitionAsync(db,row.DefinitionId,row.DefinitionRevision,ct);using var graph=JsonDocument.Parse(publication.Definition);
        History(row,row.StartedBy,"activity_"+deliveryState,null);row.Revision++;row.UpdatedAt=DateTime.UtcNow;
        if(deliveryState=="Submitted")
        {row.NodeId=Next(graph.RootElement,row.NodeId,"next");row.State="Running";await AdvanceAsync(db,row,graph.RootElement,row.StartedBy,ct);}
        else row.State="Failed";
        Changed(db,row,row.StartedBy);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    public static bool CanApprove(JsonElement node,ApprovalPrincipals principals)=>node.GetProperty("approvers").EnumerateArray().Any(x=>
    {
        var id=x.GetProperty("id").GetGuid();return x.GetProperty("type").GetString() switch{"user"=>id==principals.UserId,"group"=>principals.Groups.Contains(id),"role"=>principals.Roles.Contains(id),_=>false};
    });
    private static JsonElement Node(JsonElement graph,string id)=>graph.GetProperty("nodes").EnumerateArray().Single(x=>x.GetProperty("id").GetString()==id);
    private static string Next(JsonElement graph,string id,string outcome)=>graph.GetProperty("connections").EnumerateArray().Single(x=>x.GetProperty("from").GetString()==id&&x.GetProperty("outcome").GetString()==outcome).GetProperty("to").GetString()!;
    private static void History(ProcessInstance row,Guid actor,string outcome,string? comment)
    {
        var history=JsonNode.Parse(row.History)!.AsArray();
        if(history.Count>=2048)throw new ProcessFailure(409,"Process history limit reached.");
        history.Add(JsonSerializer.SerializeToNode(new{nodeId=row.NodeId,actor,outcome,comment,at=DateTime.UtcNow}));row.History=history.ToJsonString();
    }
    private static void Changed(ExecutionDbContext db,ProcessInstance row,Guid actor)=>db.Set<OutboxMessage>().Add(OutboxMessage.Create(row.TenantId,"ProcessChanged",new{row.Id,row.Revision,row.State,row.NodeId},actor));
}
