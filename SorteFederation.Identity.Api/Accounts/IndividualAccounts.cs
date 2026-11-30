
namespace SorteFederation.Identity.Api.Accounts;

public sealed record IndividualSignup(string Username, string Email, string DisplayName, string Password, string? MobileNumber = null);
public sealed partial class AccountService
{
    public async Task<LoginResult> SignupAsync(IndividualSignup request, CancellationToken ct)
    {
        IdentityInput.Account(request.Username, request.Email, request.DisplayName, request.Password);
        var mobile = IdentityInput.Mobile(request.MobileNumber); var owner = Guid.NewGuid(); var scope = Guid.NewGuid(); var workspace = Guid.NewGuid();

        await using var tx = await db.BeginTenantAsync(scope, ct);

        db.Tenants.Add(new() { Id = scope, Name = request.DisplayName.Trim() + "'s workspace", AccountKind = "Individual", OwnerUserId = owner, CreatedAt = Now });

        var user = new IdentityUser { Id = owner, TenantId = scope, Username = request.Username, NormalizedUsername = IdentityInput.Normalize(request.Username), Email = request.Email.Trim(), NormalizedEmail = IdentityInput.Normalize(request.Email), DisplayName = request.DisplayName.Trim(), PasswordHash = passwords.Hash(request.Password), MobileNumber = mobile };

        db.Users.Add(user); var role = Guid.NewGuid();

        db.Roles.Add(new() { Id = role, TenantId = scope, Name = "IndividualOwner", IsSystem = true, IsTenantAdmin = false });

        db.RolePermissions.AddRange(PermissionResolver.IndividualPermissions.Select(permission => new RolePermission { TenantId = scope, RoleId = role, PermissionId = permission }));

        db.UserRoles.Add(new() { TenantId = scope, UserId = owner, RoleId = role });

        db.Workspaces.Add(new() { Id = workspace, TenantId = scope, Name = "My workspace", CreatedAt = Now });

        db.Members.Add(new() { TenantId = scope, WorkspaceId = workspace, UserId = owner });

        await db.SaveChangesAsync(ct);
        var result = await SessionAsync(user, false, Guid.NewGuid(), Now.AddDays(30), ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return result;
    }
}
