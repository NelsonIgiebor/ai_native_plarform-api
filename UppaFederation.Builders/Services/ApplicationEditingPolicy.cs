namespace UppaFederation.Builders.Services;

/// <summary>
/// Provides authorization policy helpers for viewing and editing builder applications.
/// </summary>
/// <remarks>Checks authentication, system administrator status, tenant ownership, builder workspace roles, and
/// application ownership.</remarks>
public static class ApplicationEditingPolicy
{
    /// <summary>
    /// Gets the user ID from the claims in a claims principal.
    /// </summary>
    /// <param name="user">The claims principal containing the user identity.</param>
    /// <returns>The user ID from the NameIdentifier, sub, or user_id claim; otherwise, null.</returns>
    public static string? UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? user.FindFirstValue("sub") ?? user.FindFirstValue("user_id");

    /// <summary>
    /// Determines whether a user is authorized to edit a builder application.
    /// </summary>
    /// <remarks>System administrators can edit any application. Tenant and workspace administrators,
    /// workspace editors, and the application creator can edit applications within the applicable authorization
    /// scope.</remarks>
    /// <param name="user">The user whose editing permissions are evaluated.</param>
    /// <param name="app">The builder application being evaluated.</param>
    /// <returns><see langword="true"/> when the user is authenticated and authorized to edit the application; otherwise, <see
    /// langword="false"/>.</returns>
    public static bool CanEdit(ClaimsPrincipal user, BuilderApplication app)
    {
        if (user.Identity?.IsAuthenticated != true) return false;
        if (BuilderRoleNames.IsSystemAdmin(user)) return true;
        if (!Guid.TryParse(user.FindFirstValue("tenant_id") ?? user.FindFirstValue("company_id")
            ?? user.FindFirstValue("companyId"), out var tenant) || tenant != app.TenantId) return false;
        return user.IsInRole(BuilderRoleNames.TenantAdmin) || HasWorkspaceRole(user, "BuilderAdmin", "BuilderEditor")
            || (!string.IsNullOrEmpty(app.CreatedByUserId) && app.CreatedByUserId == UserId(user));
    }

    /// <summary>
    /// Determines whether a user can view a builder application.
    /// </summary>
    /// <remarks>System administrators can view every application. Other users must belong to the
    /// application's tenant and have a qualifying tenant, workspace, or creator role.</remarks>
    /// <param name="user">The user whose permissions are evaluated.</param>
    /// <param name="app">The builder application being accessed.</param>
    /// <returns><see langword="true"/> when the user is authorized to view the application; otherwise, <see langword="false"/>.</returns>
    public static bool CanView(ClaimsPrincipal user, BuilderApplication app)
    {
        if (user.Identity?.IsAuthenticated != true) return false;
        if (BuilderRoleNames.IsSystemAdmin(user)) return true;
        if (!Guid.TryParse(user.FindFirstValue("tenant_id") ?? user.FindFirstValue("company_id")
            ?? user.FindFirstValue("companyId"), out var tenant) || tenant != app.TenantId) return false;
        return user.IsInRole(BuilderRoleNames.TenantAdmin) || HasWorkspaceRole(user, "BuilderAdmin", "BuilderEditor", "BuilderViewer")
            || (!string.IsNullOrEmpty(app.CreatedByUserId) && app.CreatedByUserId == UserId(user));
    }

    public static bool HasWorkspaceRole(ClaimsPrincipal user, params string[] roles) =>
        roles.Contains(user.FindFirstValue("builder_workspace_role"), StringComparer.OrdinalIgnoreCase);
}
