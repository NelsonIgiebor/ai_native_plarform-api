using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using UppaFederation.Builders.Services;

namespace UppaFederation.Builders.Endpoints;

internal static class PublishedApplicationRuntimeAuthorization
{
    // Add the application-user scheme to the Builder API's inherited platform/workspace
    // policy only on published-runtime routes. Resource authorization still runs in each
    // handler/service and binds application-user tokens to their application claim.
    public static readonly AuthorizationPolicy Policy = new AuthorizationPolicyBuilder(
            "BuilderAppUser", JwtBearerDefaults.AuthenticationScheme, "BuilderWorkspace")
        .RequireAuthenticatedUser()
        .Build();

    public static bool MatchesApplication(System.Security.Claims.ClaimsPrincipal user, Guid tenantId, Guid applicationId)
    {
        if (!MatchesTenant(user, tenantId)) return false;
        return !user.HasClaim("builder_user", "true") ||
            Guid.TryParse(user.FindFirst("builder_application_id")?.Value, out var tokenApplicationId) &&
            tokenApplicationId == applicationId;
    }

    public static bool MatchesTenant(System.Security.Claims.ClaimsPrincipal user, Guid tenantId) =>
        BuilderTenantIdentity.MatchesTenant(user, tenantId);
}
