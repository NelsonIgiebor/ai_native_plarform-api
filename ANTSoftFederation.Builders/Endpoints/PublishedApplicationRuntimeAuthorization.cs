using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace SorteFederation.Builders.Endpoints;

internal static class PublishedApplicationRuntimeAuthorization
{
    // Add the application-user scheme to the Builder API's inherited platform/workspace
    // policy only on published-runtime routes. Resource authorization still runs in each
    // handler/service and binds application-user tokens to their application claim.
    public static readonly AuthorizationPolicy Policy = new AuthorizationPolicyBuilder(
            "BuilderAppUser", JwtBearerDefaults.AuthenticationScheme, "BuilderWorkspace")
        .RequireAuthenticatedUser()
        .Build();

    public static bool MatchesApplication(System.Security.Claims.ClaimsPrincipal user, Guid applicationId) =>
        !user.HasClaim("builder_user", "true") ||
        Guid.TryParse(user.FindFirst("builder_application_id")?.Value, out var tokenApplicationId) &&
        tokenApplicationId == applicationId;
}
