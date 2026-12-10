using System.Security.Claims;

namespace UppaFederation.Assistant;

/// <summary>
/// Trusted identity and scope extracted by the host from an authenticated request.
/// Never construct this value from model or browser supplied tenant/user claims.
/// </summary>
public sealed record AssistantRequestContext(
    Guid TenantId,
    string UserId,
    Guid? ApplicationId,
    IReadOnlySet<string> Roles,
    ClaimsPrincipal Principal)
{
    /// <summary>
    /// Creates an assistant request context from an authenticated user.
    /// </summary>
    /// <param name="principal">The authenticated principal that supplies the tenant, user, application, and role identities.</param>
    /// <param name="routeApplicationId">The optional application ID requested by the route. The ID must match the application bound to the authenticated
    /// session.</param>
    /// <returns>A request context containing the tenant, user, application, roles, and principal.</returns>
    /// <exception cref="UnauthorizedAccessException">The principal is not authenticated or does not contain valid tenant, user, or application identities, or cannot
    /// access the requested application.</exception>
    /// <exception cref="ArgumentException">The route application ID is empty.</exception>
    public static AssistantRequestContext FromAuthenticatedUser(ClaimsPrincipal principal, Guid? routeApplicationId = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("A signed-in user is required for assistant access.");

        if (!Guid.TryParse(ClaimValue(principal, "tenant_id"), out var tenantId) || tenantId == Guid.Empty)
            throw new UnauthorizedAccessException("A valid tenant identity is required for assistant access.");

        var userId = ClaimValue(principal, ClaimTypes.NameIdentifier) ?? ClaimValue(principal, "sub");
        if (string.IsNullOrWhiteSpace(userId))
            throw new UnauthorizedAccessException("A valid user identity is required for assistant access.");

        Guid? tokenApplicationId = null;
        var applicationClaim = ClaimValue(principal, "builder_application_id");
        if (!string.IsNullOrWhiteSpace(applicationClaim))
        {
            if (!Guid.TryParse(applicationClaim, out var parsedApplicationId) || parsedApplicationId == Guid.Empty)
                throw new UnauthorizedAccessException("The application identity in this session is invalid.");
            tokenApplicationId = parsedApplicationId;
        }

        if (routeApplicationId is Guid requestedApplicationId && requestedApplicationId == Guid.Empty)
            throw new ArgumentException("A valid application ID is required.", nameof(routeApplicationId));

        if (tokenApplicationId is Guid boundApplicationId && routeApplicationId is Guid routeId && boundApplicationId != routeId)
            throw new UnauthorizedAccessException("This session cannot access the requested application.");

        var roles = principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value)
            .Concat(principal.FindAll("role").Select(claim => claim.Value))
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new AssistantRequestContext(tenantId, userId, routeApplicationId ?? tokenApplicationId, roles, principal);
    }

    /// <summary>
    /// Retrieves the value of the first claim matching the specified claim type.
    /// </summary>
    /// <param name="principal">The claims principal containing the claims.</param>
    /// <param name="claimType">The type of claim to retrieve.</param>
    /// <returns>The value of the matching claim; otherwise, <see langword="null" />.</returns>
    private static string? ClaimValue(ClaimsPrincipal principal, string claimType) => principal.FindFirst(claimType)?.Value;
}
