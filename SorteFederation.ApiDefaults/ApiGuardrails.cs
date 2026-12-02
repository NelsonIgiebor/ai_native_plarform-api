using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SorteFederation.ApiDefaults;

public sealed class ApiLimits
{
    public int TenantRequestsPerMinute { get; set; } = 600;
    public int OperationRequestsPerMinute { get; set; } = 120;
    public int ConcurrentRequestsPerTenant { get; set; } = 8;
    public int RequestTimeoutSeconds { get; set; } = 10;
}
public sealed record OperationBudget(string Name, int RequestsPerMinute);

public static class ApiGuardrails
{
    public static IServiceCollection AddApiGuardrails(this IServiceCollection services, IConfiguration configuration)
    {
        ApiLimits ReadLimits()
        {
            var value = configuration.GetSection("ApiLimits").Get<ApiLimits>() ?? new();
            if (value.TenantRequestsPerMinute < 1 || value.OperationRequestsPerMinute < 1 || value.ConcurrentRequestsPerTenant < 1 || value.RequestTimeoutSeconds is < 1 or > 120)
                throw new InvalidOperationException("Invalid API limit configuration.");
            return value;
        }
        services.AddRequestTimeouts(options => options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromSeconds(ReadLimits().RequestTimeoutSeconds), TimeoutStatusCode = 504,
            WriteTimeoutResponse = http => Results.Problem(statusCode: 504, title: "Request deadline exceeded.").ExecuteAsync(http)
        });
        services.AddRateLimiter(options =>
        {
            var limits = ReadLimits();
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPartition.GetFixedWindowLimiter(Partition(context), _ =>
                    new FixedWindowRateLimiterOptions { PermitLimit = limits.TenantRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })),
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    var budget = context.GetEndpoint()?.Metadata.GetMetadata<OperationBudget>();
                    var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";
                    var key = $"{Partition(context)}:{budget?.Name ?? context.Request.Method + route}";
                    var cap = budget is null ? limits.OperationRequestsPerMinute : configuration.GetValue<int?>($"ApiLimits:Operations:{budget.Name}") ?? budget.RequestsPerMinute;
                    if (cap < 1) cap = limits.OperationRequestsPerMinute;
                    return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                        { PermitLimit = cap, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
                }),
                PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPartition.GetConcurrencyLimiter(Partition(context), _ =>
                    new ConcurrencyLimiterOptions { PermitLimit = limits.ConcurrentRequestsPerTenant, QueueLimit = 0 })));
            options.RejectionStatusCode = 429;
            options.OnRejected = async (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await Results.Problem(statusCode: 429, title: "API capacity limit reached.", detail: "Retry later; requests are not queued.").ExecuteAsync(context.HttpContext);
            };
        });
        return services;
    }

    private static bool TryTenantId(ClaimsPrincipal user, out Guid tenantId)
    {
        foreach (var claimType in new[] { "tenant_id", "tenantId", "company_id", "companyId" })
        {
            if (Guid.TryParse(user.FindFirstValue(claimType), out tenantId) && tenantId != Guid.Empty)
                return true;
        }

        tenantId = Guid.Empty;
        return false;
    }

    private static string Partition(HttpContext http) => TryTenantId(http.User, out var tenant)
        ? $"tenant:{tenant}" : http.User.Identity?.IsAuthenticated == true
            ? $"user:{http.User.FindFirstValue("sub")}" : $"ip:{http.Connection.RemoteIpAddress}";

    public static RouteHandlerBuilder RequireServicePermission(this RouteHandlerBuilder builder, string permission, bool tenantRequired = false) => builder
        .RequireAuthorization(policy => policy.RequireAssertion(context => context.User.Identity?.IsAuthenticated == true &&
            ((context.User.IsSystemAdmin() && (!tenantRequired || TryTenantId(context.User, out _))) || TryTenantId(context.User, out _) && context.User.HasClaim("permissions", permission))))
        .WithMetadata(new DataScopeMetadata(tenantRequired ? "tenant" : "execution"));

    public static IApplicationBuilder UseSystemOwnerScope(this IApplicationBuilder app) => app.Use(async(context,next)=>
    {
        // An explicit owner is accepted only AFTER authentication and only for SystemAdmin.
        // Ordinary accounts always retain the owner in their signed token.
        if(context.User.IsSystemAdmin() && Guid.TryParse(context.Request.Headers["X-Sorte-Owner"],out var owner) && owner!=Guid.Empty)
        {
            var identity=new ClaimsIdentity(context.User.Identity as ClaimsIdentity);
            foreach(var claim in identity.FindAll("tenant_id").ToArray())identity.RemoveClaim(claim);
            identity.AddClaim(new Claim("tenant_id",owner.ToString()));context.User=new ClaimsPrincipal(identity);
        }
        await next(context);
    });
}
