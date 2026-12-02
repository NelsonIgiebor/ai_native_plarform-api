using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SorteFederation.Messaging;

namespace SorteFederation.Workflows;

public sealed class ScheduleDefinition
{
    public Guid TenantId {get;set;}
    public Guid Id {get;set;}
    public int Revision {get;set;}
    public string Cron {get;set;}="";
    public string TimeZone {get;set;}="UTC";
    public bool Enabled {get;set;}
    public string Envelope {get;set;}="";
    public string TaskType {get;set;}="";
    public string Definition {get;set;}="{}";
    public int AppliedRevision {get;set;}
    public int ReconcileAttempts {get;set;}
    public DateTime? RetryAt {get;set;}
    public string? LastError {get;set;}
    public DateTime UpdatedAt {get;set;}=DateTime.UtcNow;
}
public sealed class EmailDelivery
{
    public Guid TenantId {get;set;}
    public string DispatchId {get;set;}="";
    public string State {get;set;}="Sending";
    public DateTime CreatedAt {get;set;}=DateTime.UtcNow;
    public DateTime UpdatedAt {get;set;}=DateTime.UtcNow;
}
public sealed class ExecutionDbContext(DbContextOptions<ExecutionDbContext> options):DbContext(options),IMessageTenantContext
{
    public Guid? TenantId {get;private set;}
    public void UseTenant(Guid tenant)
    {
        if(tenant==Guid.Empty||TenantId is not null&&TenantId!=tenant)throw new ArgumentException("Invalid execution tenant.");
        TenantId=tenant;
    }
    public DbSet<ScheduleDefinition> Schedules=>Set<ScheduleDefinition>();
    public async Task<IDbContextTransaction> BeginTenantAsync(Guid tenant,CancellationToken ct)
    {
        UseTenant(tenant);
        var transaction=await Database.BeginTransactionAsync(ct);
        await Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.tenant_id', {tenant.ToString()}, true)",ct);
        return transaction;
    }
    public DbSet<DesignerPublication> Publications=>Set<DesignerPublication>();
    public DbSet<ProcessInstance> Processes=>Set<ProcessInstance>();
    public DbSet<ProcessDispatch> ProcessDispatches=>Set<ProcessDispatch>();
    public DbSet<EmailDelivery> EmailDeliveries=>Set<EmailDelivery>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("execution");
        model.AddPlatformOutbox();
        model.Entity<ProcessDispatch>().ToTable("process_dispatches").HasKey(x=>x.Id);
        model.Entity<ProcessDispatch>().HasQueryFilter(x=>TenantId!=null&&x.TenantId==TenantId);
        model.Entity<DesignerPublication>().ToTable("designer_publications").HasKey(x=>new{x.TenantId,x.Kind,x.Id,x.Revision});
        model.Entity<DesignerPublication>().Property(x=>x.Definition).HasColumnType("jsonb");
        model.Entity<DesignerPublication>().HasQueryFilter(x=>TenantId!=null&&x.TenantId==TenantId);
        model.Entity<ProcessInstance>().ToTable("process_instances").HasKey(x=>new{x.TenantId,x.Id});
        model.Entity<ProcessInstance>().Property(x=>x.Revision).IsConcurrencyToken();
        model.Entity<ProcessInstance>().Property(x=>x.Input).HasColumnType("jsonb");
        model.Entity<ProcessInstance>().Property(x=>x.History).HasColumnType("jsonb");
        model.Entity<ProcessInstance>().HasQueryFilter(x=>TenantId!=null&&x.TenantId==TenantId);
        model.Entity<ScheduleDefinition>().ToTable("schedules").HasKey(x=>new{x.TenantId,x.Id});
        model.Entity<ScheduleDefinition>().Property(x=>x.Revision).IsConcurrencyToken();
        model.Entity<ScheduleDefinition>().Property(x=>x.Definition).HasColumnType("jsonb");
        model.Entity<ScheduleDefinition>().HasQueryFilter(x=>TenantId!=null&&x.TenantId==TenantId);
        model.Entity<EmailDelivery>().ToTable("email_deliveries").HasKey(x=>new{x.TenantId,x.DispatchId});
        model.Entity<EmailDelivery>().HasQueryFilter(x=>TenantId!=null&&x.TenantId==TenantId);
        foreach(var entity in model.Model.GetEntityTypes())foreach(var p in entity.GetProperties())
            p.SetColumnName(string.Concat(p.Name.Select((c,i)=>char.IsUpper(c)&&i>0?"_"+char.ToLowerInvariant(c):char.ToLowerInvariant(c).ToString())));
    }
}
