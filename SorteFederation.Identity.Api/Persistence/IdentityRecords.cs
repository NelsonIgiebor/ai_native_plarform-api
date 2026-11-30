namespace SorteFederation.Identity.Api.Persistence;

public sealed class Tenant
{
    public string AccountKind { get; set; } = "Enterprise";
    public Guid? OwnerUserId { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class IdentityUser
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public bool IsSystemAdmin { get; set; }
    public bool IsServiceAccount { get; set; }
    public string Username { get; set; } = "";
    public string NormalizedUsername { get; set; } = "";
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string? MobileNumber { get; set; }
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool Disabled { get; set; }
    public int PermissionVersion { get; set; } = 1;
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public string? ProtectedTotpSecret { get; set; }
    public string? PendingProtectedTotpSecret { get; set; }
    public long LastTotpStep { get; set; } = -1;
}

public sealed class Workspace
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class WorkspaceMember
{
    public Guid TenantId { get; set; }
    public Guid WorkspaceId { get; set; }
    public Guid UserId { get; set; }
}

public sealed class RefreshToken
{
    public string TokenHash { get; set; } = "";
    public Guid FamilyId { get; set; }
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool MfaVerified { get; set; }
}

public sealed class SigningKeyRecord
{
    public string Id { get; set; } = "active";
    public string KeyId { get; set; } = "";
    public string ProtectedPrivateKey { get; set; } = "";
}

public sealed class AuditEvent
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Role
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public bool IsSystem { get; set; }
    public bool IsTenantAdmin { get; set; }
}

public sealed class Group
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
}

public sealed class Permission
{
    public string Id { get; set; } = "";
}

public sealed class SystemRole { public string Id { get; set; } = ""; }
public sealed class SystemUserRole { public Guid UserId { get; set; } public string RoleId { get; set; } = ""; }

public sealed class UserRole { public Guid TenantId { get; set; } public Guid UserId { get; set; } public Guid RoleId { get; set; } }
public sealed class UserGroup { public Guid TenantId { get; set; } public Guid UserId { get; set; } public Guid GroupId { get; set; } }
public sealed class UserPermission { public Guid TenantId { get; set; } public Guid UserId { get; set; } public string PermissionId { get; set; } = ""; }
public sealed class RolePermission { public Guid TenantId { get; set; } public Guid RoleId { get; set; } public string PermissionId { get; set; } = ""; }
public sealed class GroupRole { public Guid TenantId { get; set; } public Guid GroupId { get; set; } public Guid RoleId { get; set; } }
public sealed class GroupPermission { public Guid TenantId { get; set; } public Guid GroupId { get; set; } public string PermissionId { get; set; } = ""; }
public sealed class RecoveryCode { public Guid UserId { get; set; } public string CodeHash { get; set; } = ""; }
public sealed class MfaChallenge
{
    public string TokenHash { get; set; } = "";
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public sealed class IntegrationCredential
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string Username { get; set; } = "";
    public string SecretHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

// Identity bootstrap records are private to the identity service, never generic tenant CRUD.
public sealed class ExternalLogin { public string Provider {get;set;} = ""; public string Subject {get;set;} = ""; public Guid UserId {get;set;} }
public sealed class ExternalGrant { public string TokenHash {get;set;} = ""; public string Provider {get;set;} = ""; public string Subject {get;set;} = ""; public DateTimeOffset ExpiresAt {get;set;} public int Attempts {get;set;} }


