
namespace UppaFederation.Builders.Data;

public sealed class TenantRuntimeDbContext(DbContextOptions<TenantRuntimeDbContext> options, Guid tenantId = default) : DbContext(options)
{
    public Guid TenantId { get; } = tenantId;
    public DbSet<BuilderRecord> Records => Set<BuilderRecord>();
    public DbSet<BuilderRecordRelationship> RecordRelationships => Set<BuilderRecordRelationship>();
    public DbSet<BuilderWorkflowInstance> WorkflowInstances => Set<BuilderWorkflowInstance>();
    public DbSet<BuilderWorkflowTask> WorkflowTasks => Set<BuilderWorkflowTask>();
    public DbSet<BuilderWorkflowAction> WorkflowActions => Set<BuilderWorkflowAction>();
    public DbSet<BuilderWorkflowTriggerOutbox> WorkflowTriggerOutbox => Set<BuilderWorkflowTriggerOutbox>();
    public DbSet<BuilderWebhookReceipt> WebhookReceipts => Set<BuilderWebhookReceipt>();
    public DbSet<BuilderRuleTriggerOutbox> RuleTriggerOutbox => Set<BuilderRuleTriggerOutbox>();
    public DbSet<BuilderKnowledgeDocument> KnowledgeDocuments => Set<BuilderKnowledgeDocument>();
    public DbSet<BuilderKnowledgeChunk> KnowledgeChunks => Set<BuilderKnowledgeChunk>();
    public DbSet<BuilderSupportTicket> SupportTickets => Set<BuilderSupportTicket>();
    public DbSet<BuilderSupportComment> SupportComments => Set<BuilderSupportComment>();
    protected override void OnModelCreating(ModelBuilder m) {
        m.HasDefaultSchema("builders_runtime");
        m.HasPostgresExtension("vector");
        m.Entity<BuilderRecord>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderRecordRelationship>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderWorkflowInstance>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderWorkflowTask>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderWorkflowAction>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderWorkflowTriggerOutbox>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderWebhookReceipt>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderRuleTriggerOutbox>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderKnowledgeDocument>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderKnowledgeChunk>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderSupportTicket>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderSupportComment>().HasQueryFilter(x => x.TenantId == TenantId);
        m.Entity<BuilderRecord>().Property(x=>x.DataJson).HasColumnType("jsonb");
        m.Entity<BuilderRecord>().Property(x => x.Version).IsConcurrencyToken();
        m.Entity<BuilderRecord>().HasIndex(x => new { x.TenantId, x.ObjectId, x.UpdatedAt });
        m.Entity<BuilderRecord>().HasIndex(x => new { x.TenantId, x.ObjectId, x.Id });
        m.Entity<BuilderRecordRelationship>().HasIndex(x=>new{x.TenantId,x.RelationshipId,x.SourceRecordId,x.TargetRecordId}).IsUnique();
        m.Entity<BuilderWorkflowInstance>().HasIndex(x => new { x.TenantId, x.WorkflowId, x.RecordId }).IsUnique().HasFilter("\"Status\" = 0");
        m.Entity<BuilderWorkflowInstance>().Property(x => x.Version).IsConcurrencyToken();
        m.Entity<BuilderWorkflowInstance>().Property(x => x.WorkflowDefinitionJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowInstance>().Property(x => x.TriggerDataJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowInstance>().Property(x => x.ExecutionStateJson)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb");
        m.Entity<BuilderWorkflowInstance>().HasIndex(x => new { x.TenantId, x.TriggerEventId }).IsUnique()
            .HasFilter("\"TriggerEventId\" IS NOT NULL");
        m.Entity<BuilderWorkflowTask>().Property(x => x.Version).IsConcurrencyToken();
        m.Entity<BuilderWorkflowTask>().Property(x => x.ExecutionContextJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowTask>().Property(x => x.NotificationAttempts).HasDefaultValue(0);
        m.Entity<BuilderWorkflowTask>().Property(x => x.NotificationGeneration).HasDefaultValue(0);
        m.Entity<BuilderWorkflowTask>().Property(x => x.NotificationLastError).HasMaxLength(4000);
        m.Entity<BuilderWorkflowTask>().Property(x => x.DecisionOutcome).HasMaxLength(32);
        m.Entity<BuilderWorkflowTask>().Property(x => x.DecisionComment).HasMaxLength(2000);
        m.Entity<BuilderWorkflowTask>().Property(x => x.DecidedByUserId).HasMaxLength(200);
        m.Entity<BuilderWorkflowInstance>().HasMany(x=>x.Tasks).WithOne(x=>x.WorkflowInstance).HasForeignKey(x=>x.WorkflowInstanceId).OnDelete(DeleteBehavior.Cascade); 
        m.Entity<BuilderWorkflowTask>().HasIndex(x=>new{x.TenantId,x.Completed,x.Activated,x.DueAt,x.RetryAt});
        m.Entity<BuilderWorkflowTask>().HasIndex(x => new { x.TenantId, x.Completed, x.AssignedTo, x.CreatedAt });
        m.Entity<BuilderWorkflowTask>().HasIndex(x => new { x.TenantId, x.NotificationSentAt, x.NotificationRetryAt, x.NotificationLeaseAt });
        m.Entity<BuilderWorkflowAction>().Property(x => x.NodeId).HasMaxLength(200);
        m.Entity<BuilderWorkflowAction>().Property(x => x.NodeType).HasMaxLength(32);
        m.Entity<BuilderWorkflowAction>().Property(x => x.PayloadJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowAction>().Property(x => x.ExecutionContextJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowAction>().Property(x => x.LastError).HasMaxLength(4000);
        m.Entity<BuilderWorkflowAction>().HasIndex(x => new { x.TenantId, x.Status, x.RetryAt });
        m.Entity<BuilderWorkflowAction>().HasIndex(x => new { x.TenantId, x.WorkflowInstanceId, x.NodeId }).IsUnique();
        m.Entity<BuilderWorkflowAction>().HasOne<BuilderWorkflowInstance>().WithMany()
            .HasForeignKey(x => x.WorkflowInstanceId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<BuilderWorkflowTriggerOutbox>().Property(x => x.EventName).HasMaxLength(32);
        m.Entity<BuilderWorkflowTriggerOutbox>().Property(x => x.DataJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowTriggerOutbox>().Property(x => x.WorkflowDefinitionJson).HasColumnType("jsonb");
        m.Entity<BuilderWorkflowTriggerOutbox>().Property(x => x.LastError).HasMaxLength(4000);
        m.Entity<BuilderWorkflowTriggerOutbox>().HasIndex(x => new { x.TenantId, x.Status, x.RetryAt });
        m.Entity<BuilderWebhookReceipt>().Property(x => x.DeliveryId).HasMaxLength(200);
        m.Entity<BuilderWebhookReceipt>().Property(x => x.BodySha256).HasMaxLength(64);
        m.Entity<BuilderWebhookReceipt>().HasIndex(x => new { x.TenantId, x.ConnectorId, x.DeliveryId }).IsUnique();
        m.Entity<BuilderRuleTriggerOutbox>().Property(x => x.EventName).HasMaxLength(32);
        m.Entity<BuilderRuleTriggerOutbox>().Property(x => x.DataJson).HasColumnType("jsonb");
        m.Entity<BuilderRuleTriggerOutbox>().Property(x => x.LastError).HasMaxLength(4000);
        m.Entity<BuilderRuleTriggerOutbox>().HasIndex(x => new { x.TenantId, x.Status, x.RetryAt });
        m.Entity<BuilderWorkflowInstance>().HasIndex(x => new { x.TenantId, x.CreatedAt });
        m.Entity<BuilderKnowledgeDocument>().HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
        m.Entity<BuilderKnowledgeDocument>().HasIndex(x => new { x.TenantId, x.ApplicationId, x.Published });
        m.Entity<BuilderSupportTicket>().HasIndex(x => new { x.TenantId, x.ApplicationId, x.Status, x.UpdatedAt });
        m.Entity<BuilderSupportComment>().HasIndex(x => new { x.TenantId, x.TicketId, x.CreatedAt });
        m.Entity<BuilderSupportTicket>().HasMany(x => x.Comments).WithOne(x => x.Ticket).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        m.Entity<BuilderKnowledgeDocument>().Property(x => x.MetadataJson).HasColumnType("jsonb");
        m.Entity<BuilderKnowledgeChunk>().HasIndex(x => new { x.TenantId, x.DocumentId, x.Ordinal }).IsUnique();
        m.Entity<BuilderKnowledgeChunk>().Property(x => x.Embedding).HasColumnType("vector(1536)");
        m.Entity<BuilderKnowledgeChunk>().HasIndex(x => x.Embedding).HasMethod("hnsw").HasOperators("vector_cosine_ops");
    }

    public override int SaveChanges()
    {
        EnsureTenantWrites();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureTenantWrites();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void EnsureTenantWrites()
    {
        if (TenantId == Guid.Empty || ChangeTracker.Entries<BuilderEntity>()
                .Any(x => (x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) && x.Entity.TenantId != TenantId))
            throw new InvalidOperationException("Runtime changes must belong to the selected tenant.");
    }

}
