using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace UppaFederation.Messaging;

public sealed class OutboxMessage
{
    public Guid Id {get;set;}
    public Guid TenantId {get;set;}
    public string Envelope {get;set;}="{}";
    public DateTime CreatedAt {get;set;}=DateTime.UtcNow;
    public DateTime? PublishedAt {get;set;}
    public DateTime NextAttempt {get;set;}=DateTime.UtcNow;
    public int Attempts {get;set;}
    public static OutboxMessage Create(Guid tenant,string eventName,object data,Guid? userId=null,bool userFacing=true)
    {
        if(tenant==Guid.Empty)throw new ArgumentException("Tenant required.");
        var message=new RealtimeEvent{TenantId=tenant,EventName=eventName,UserId=userId?.ToString(),UserFacing=userFacing,Data=JsonSerializer.SerializeToElement(data)};
        return new(){Id=message.EventId,TenantId=tenant,Envelope=JsonSerializer.Serialize(message,JsonOptions)};
    }
    internal static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
}
public static class OutboxModel
{
    public static void AddPlatformOutbox(this ModelBuilder model)
    {
        var entity=model.Entity<OutboxMessage>().ToTable("outbox","messaging");entity.HasKey(x=>x.Id);

        entity.Property(x=>x.Envelope).HasColumnType("jsonb");

        var inbox=model.Entity<InboxReceipt>().ToTable("inbox","messaging");inbox.HasKey(x=>new{x.TenantId,x.Consumer,x.MessageId});

        foreach(var p in inbox.Metadata.GetProperties())p.SetColumnName(string.Concat(p.Name.Select((c,i)=>char.IsUpper(c)&&i>0?"_"+char.ToLowerInvariant(c):char.ToLowerInvariant(c).ToString())));
        // Private service state read by the dispatcher, never exposed as tenant CRUD.
        foreach(var p in entity.Metadata.GetProperties())p.SetColumnName(string.Concat(p.Name.Select((c,i)=>char.IsUpper(c)&&i>0?"_"+char.ToLowerInvariant(c):char.ToLowerInvariant(c).ToString())));
    }
}
public static class MessagingDatabase
{
    public static async Task EnsureOutboxAsync(NpgsqlConnection connection,NpgsqlTransaction transaction,string runtimeRole,CancellationToken ct)
    {
        await using(var schema=new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS messaging;
            CREATE TABLE IF NOT EXISTS messaging.outbox(
              id uuid PRIMARY KEY,tenant_id uuid NOT NULL,envelope jsonb NOT NULL,
              created_at timestamptz NOT NULL DEFAULT now(),published_at timestamptz,
              next_attempt timestamptz NOT NULL DEFAULT now(),attempts integer NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS outbox_pending ON messaging.outbox(next_attempt) WHERE published_at IS NULL;
            CREATE TABLE IF NOT EXISTS messaging.inbox(tenant_id uuid NOT NULL,consumer text NOT NULL,message_id uuid NOT NULL,applied_at timestamptz NOT NULL DEFAULT now(),PRIMARY KEY(tenant_id,consumer,message_id));
            """,connection,transaction))await schema.ExecuteNonQueryAsync(ct);
        await using var format=new NpgsqlCommand("SELECT format('GRANT USAGE ON SCHEMA messaging TO %I; GRANT SELECT,INSERT,UPDATE ON messaging.outbox TO %I; GRANT SELECT,INSERT ON messaging.inbox TO %I',@role,@role,@role)",connection,transaction);
        format.Parameters.AddWithValue("role",runtimeRole);
        await using var grants=new NpgsqlCommand((string)(await format.ExecuteScalarAsync(ct))!,connection,transaction);await grants.ExecuteNonQueryAsync(ct);
    }
}

public sealed class OutboxDispatcher<TContext>(IServiceScopeFactory scopes,IRealtimeEventBus bus,ILogger<OutboxDispatcher<TContext>> logger):BackgroundService where TContext:DbContext
{
    public async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        await using var scope=scopes.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<TContext>();await using var tx=await db.Database.BeginTransactionAsync(ct);
        var rows=await db.Set<OutboxMessage>().FromSqlInterpolated($"SELECT * FROM messaging.outbox WHERE published_at IS NULL AND next_attempt<={DateTime.UtcNow} ORDER BY next_attempt FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct);
        if(rows.Count==0)return false;var row=rows[0];row.Attempts++;
        try
        {
            var message=JsonSerializer.Deserialize<RealtimeEvent>(row.Envelope,OutboxMessage.JsonOptions)??throw new InvalidOperationException("Invalid outbox envelope.");
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(3));
            await bus.PublishAsync(message,deadline.Token);row.PublishedAt=DateTime.UtcNow;
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception){row.NextAttempt=DateTime.UtcNow.AddSeconds(Math.Min(300,1<<Math.Min(row.Attempts,8)));}
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try{for(var i=0;i<100&&await DispatchOneAsync(stoppingToken);i++){}}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogError("Outbox dispatcher unavailable; committed events remain queued.");}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}
