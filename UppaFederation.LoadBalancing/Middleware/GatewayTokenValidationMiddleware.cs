
namespace UppaFederation.LoadBalancing.Middleware;

/// <summary>
/// Enforces authentication at the gateway before a request can reach YARP.
/// Authentication entry points, health probes, CORS preflight, and HMAC-protected
/// integration webhook ingress are public at the gateway.
/// </summary>
public sealed class GatewayTokenValidationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (IsPublicRequest(context))
        {
            await next(context);
            return;
        }

        var scheme = context.Request.Headers.Authorization.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)
            ? "GatewayBasic"
            : null;
        var result = await context.AuthenticateAsync(scheme);
        if (!result.Succeeded && scheme is null)
            result = await context.AuthenticateAsync("BuilderAppUser");
        if (!result.Succeeded && scheme is null)
            result = await context.AuthenticateAsync("BuilderWorkspace");
        if (!result.Succeeded)
        {
            await context.ChallengeAsync();
            return;
        }

        context.User = result.Principal!;
        await next(context);
    }

    private static bool IsPublicRequest(HttpContext context)
    {
        if (HttpMethods.IsOptions(context.Request.Method)) return true;

        var path = context.Request.Path;
        if (path.StartsWithSegments("/health") || path.StartsWithSegments("/alive")) return true;

        // The Builders endpoint verifies an HMAC signature before accepting the
        // request. Keep this exception constrained to POST + one GUID segment;
        // all other /builder requests still require a user JWT at the gateway.
        if (HttpMethods.IsPost(context.Request.Method) &&
            path.StartsWithSegments("/builder/integration-webhooks", out var remaining) &&
            Guid.TryParse(remaining.Value?.Trim('/'), out _))
            return true;

        return path.Equals("/auth", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("/auth/login", StringComparison.OrdinalIgnoreCase) ||
               path.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase);
    }
}
