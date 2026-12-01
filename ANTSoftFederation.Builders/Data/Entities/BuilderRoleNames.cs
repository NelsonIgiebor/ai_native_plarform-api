namespace SorteFederation.Builders.Data.Domain;

using System.Security.Claims;

public static class BuilderRoleNames
{
    public const string SystemAdmin = "SystemAdmin";
    public const string SysAdmin = "sysAdmin";
    public const string TenantAdmin = "TenantAdmin";
    public const string Developer = "Developer";
    public const string User = "User";

    public static bool IsTenantAdmin(ClaimsPrincipal? user)
    {
        if (user is null) return false;

        return user.Claims.Any(claim =>
            (claim.Type == ClaimTypes.Role || claim.Type.Equals("role", StringComparison.OrdinalIgnoreCase) ||
             claim.Type.Equals("roles", StringComparison.OrdinalIgnoreCase)) &&
            (claim.Value.Equals(TenantAdmin, StringComparison.OrdinalIgnoreCase) ||
             claim.Value.Equals("Tenant Admin", StringComparison.OrdinalIgnoreCase)));

    }

    /// <summary>Platform administrator roles are never subject to tenant subscription or builder business limits.</summary>
    public static bool IsSystemAdmin(ClaimsPrincipal? user)
    {
        if (user is null) return false;

        return user.IsInRole(SystemAdmin) || user.IsInRole(SysAdmin) || user.Claims.Any(claim =>
            (claim.Type == ClaimTypes.Role || claim.Type.Equals("role", StringComparison.OrdinalIgnoreCase) ||
             claim.Type.Equals("roles", StringComparison.OrdinalIgnoreCase)) &&
            (claim.Value.Equals(SystemAdmin, StringComparison.OrdinalIgnoreCase) ||
             claim.Value.Equals(SysAdmin, StringComparison.OrdinalIgnoreCase)));
    }
}
