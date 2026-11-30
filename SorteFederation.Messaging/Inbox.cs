using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace SorteFederation.Messaging;

public interface IMessageTenantContext
{Task<IDbContextTransaction> BeginTenantAsync(Guid tenant,CancellationToken ct);}
public sealed class InboxReceipt
{
    public Guid TenantId {get;set;}
    public string Consumer {get;set;}="";
    public Guid MessageId {get;set;}
    public DateTime AppliedAt {get;set;}=DateTime.UtcNow;
}
public interface IMessageInboxProcessor
{Task ProcessAsync(string consumer,RealtimeEvent message,CancellationToken ct);}
public sealed class MessageInboxProcessor<TContext>(IServiceScopeFactory scopes):IMessageInboxProcessor where TContext:DbContext,IMessageTenantContext
{
    public async Task ProcessAsync(string consumer,RealtimeEvent message,CancellationToken ct)
    {
        await using var scope=scopes.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<TContext>();
        await using var tx=await db.BeginTenantAsync(message.TenantId,ct);
        db.Set<InboxReceipt>().Add(new(){TenantId=message.TenantId,Consumer=consumer,MessageId=message.EventId});
        try{await db.SaveChangesAsync(ct);}
        catch(DbUpdateException ex)when(ex.InnerException is PostgresException{SqlState:PostgresErrorCodes.UniqueViolation}){return;}
        // Handlers resolve the same scoped context and transaction. External side
        // effects must use a durable job/outbox rather than perform network writes here.
        foreach(var handler in scope.ServiceProvider.GetServices<IRealtimeEventHandler>())await handler.HandleAsync(message,ct);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
}
