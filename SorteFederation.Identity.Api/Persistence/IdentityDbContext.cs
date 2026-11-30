using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage; 

namespace SorteFederation.Identity.Api.Persistence;

public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options), IMessageTenantContext
{
    // Never populated from request bodies, headers or route tenant IDs.
    public Guid? TenantId { get; private set; }
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<ExternalGrant> ExternalGrants => Set<ExternalGrant>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<IdentityUser> Users => Set<IdentityUser>();
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMember> Members => Set<WorkspaceMember>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<SigningKeyRecord> SigningKeys => Set<SigningKeyRecord>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserGroup> UserGroups => Set<UserGroup>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<GroupRole> GroupRoles => Set<GroupRole>();
    public DbSet<GroupPermission> GroupPermissions => Set<GroupPermission>();
    public DbSet<MfaChallenge> MfaChallenges => Set<MfaChallenge>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();
    public DbSet<SystemRole> SystemRoles => Set<SystemRole>();
    public DbSet<SystemUserRole> SystemUserRoles => Set<SystemUserRole>();
    public DbSet<IntegrationCredential> IntegrationCredentials => Set<IntegrationCredential>();

    public async Task<IDbContextTransaction> BeginTenantAsync(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || TenantId is not null && TenantId != tenantId)
            throw new InvalidOperationException("Invalid tenant context.");
        TenantId = tenantId;
        var transaction = await Database.BeginTransactionAsync(ct);
        await UseTenantAsync(tenantId, ct);
        return transaction;
    }

    public async Task UseTenantAsync(Guid tenantId, CancellationToken ct)
    {
        if (Database.CurrentTransaction is null || tenantId == Guid.Empty || TenantId is not null && TenantId != tenantId)
            throw new InvalidOperationException("Tenant context requires a transaction.");
        TenantId = tenantId;
        await Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.tenant_id', {tenantId.ToString()}, true)", ct);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("identity");
        model.Entity<ExternalLogin>().ToTable("external_logins").HasKey(x => new {x.Provider, x.Subject});
        model.Entity<ExternalLogin>().HasIndex(x => new {x.UserId, x.Provider}).IsUnique();
        model.Entity<ExternalGrant>().ToTable("external_grants").HasKey(x => x.TokenHash);
        model.AddPlatformOutbox();
        model.Entity<Tenant>().ToTable("tenants").HasKey(x => x.Id);
        model.Entity<IdentityUser>().ToTable("users").HasKey(x => x.Id);
        model.Entity<Workspace>().ToTable("workspaces").HasKey(x => x.Id);
        model.Entity<WorkspaceMember>().ToTable("workspace_members").HasKey(x => new { x.WorkspaceId, x.UserId });
        model.Entity<RefreshToken>().ToTable("refresh_tokens").HasKey(x => x.TokenHash);
        model.Entity<SigningKeyRecord>().ToTable("signing_keys").HasKey(x => x.Id);
        model.Entity<AuditEvent>().ToTable("audit_events").HasKey(x => x.Id);
        model.Entity<Role>().ToTable("roles").HasKey(x => x.Id);
        model.Entity<Group>().ToTable("groups").HasKey(x => x.Id);
        model.Entity<Permission>().ToTable("permissions").HasKey(x => x.Id);
        model.Entity<UserRole>().ToTable("user_roles").HasKey(x => new { x.TenantId, x.UserId, x.RoleId });
        model.Entity<UserGroup>().ToTable("user_groups").HasKey(x => new { x.TenantId, x.UserId, x.GroupId });
        model.Entity<UserPermission>().ToTable("user_permissions").HasKey(x => new { x.TenantId, x.UserId, x.PermissionId });
        model.Entity<RolePermission>().ToTable("role_permissions").HasKey(x => new { x.TenantId, x.RoleId, x.PermissionId });
        model.Entity<GroupRole>().ToTable("group_roles").HasKey(x => new { x.TenantId, x.GroupId, x.RoleId });
        model.Entity<GroupPermission>().ToTable("group_permissions").HasKey(x => new { x.TenantId, x.GroupId, x.PermissionId });
        model.Entity<MfaChallenge>().ToTable("mfa_challenges").HasKey(x => x.TokenHash);
        model.Entity<RecoveryCode>().ToTable("recovery_codes").HasKey(x => new { x.UserId, x.CodeHash });
        model.Entity<SystemRole>().ToTable("system_roles").HasKey(x => x.Id);
        model.Entity<SystemUserRole>().ToTable("system_user_roles").HasKey(x => new { x.UserId, x.RoleId });
        model.Entity<IntegrationCredential>().ToTable("integration_credentials").HasKey(x => x.Id);
        model.Entity<IntegrationCredential>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<IdentityUser>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        model.Entity<Workspace>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        model.Entity<Role>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        model.Entity<Group>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        model.Entity<AuditEvent>().HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId);
        model.Entity<WorkspaceMember>().HasOne<Workspace>().WithMany().HasForeignKey(x => new { x.TenantId, x.WorkspaceId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        // SQL enforces composite tenant/user FKs. EF uses the user PK for write ordering,
        // allowing the separate, tenantless SystemAdmin account to remain nullable.
        model.Entity<WorkspaceMember>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<UserRole>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<UserRole>().HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        model.Entity<UserGroup>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<UserGroup>().HasOne<Group>().WithMany().HasForeignKey(x => new { x.TenantId, x.GroupId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        model.Entity<UserPermission>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<RolePermission>().HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        model.Entity<GroupRole>().HasOne<Group>().WithMany().HasForeignKey(x => new { x.TenantId, x.GroupId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        model.Entity<GroupRole>().HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        model.Entity<GroupPermission>().HasOne<Group>().WithMany().HasForeignKey(x => new { x.TenantId, x.GroupId }).HasPrincipalKey(x => new { x.TenantId, x.Id });
        model.Entity<RefreshToken>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<MfaChallenge>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<RecoveryCode>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<SystemUserRole>().HasOne<IdentityUser>().WithMany().HasForeignKey(x => x.UserId);
        model.Entity<SystemUserRole>().HasOne<SystemRole>().WithMany().HasForeignKey(x => x.RoleId);
        model.Entity<Tenant>().HasQueryFilter(x => TenantId != null && x.Id == TenantId);
        model.Entity<IdentityUser>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<Workspace>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<WorkspaceMember>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<AuditEvent>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<Role>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<Group>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<UserRole>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<UserGroup>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<UserPermission>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<RolePermission>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<GroupRole>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<GroupPermission>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        model.Entity<IntegrationCredential>().HasQueryFilter(x => TenantId != null && x.TenantId == TenantId);
        // Credential/session bootstrap lookups are private to Identity.Api. RLS applies
        // to tenant-facing records; users/sessions are not exposed as generic CRUD.
        foreach (var entity in model.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(string.Concat(property.Name.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString())));
    }

    public void Audit(Guid tenantId, Guid userId, string action, DateTimeOffset now)
    {
        AuditEvents.Add(new(){ Id = Guid.NewGuid(), TenantId = tenantId, UserId = userId, Action = action, CreatedAt = now });
        Set<OutboxMessage>().Add(OutboxMessage.Create(tenantId,"IdentityChanged",new{action},userId,userFacing:false));
    }
}

