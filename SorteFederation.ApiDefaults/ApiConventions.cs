using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Authentication;

namespace SorteFederation.ApiDefaults;

public interface IEndpointModule { void Map(IEndpointRouteBuilder app); }
public sealed record PublicContractMetadata;
public sealed record PublicIdentityMetadata;
public sealed record DataScopeMetadata(string Scope);

public static class ApiConventions
{
    public static IEndpointRouteBuilder MapEndpointModules(this IEndpointRouteBuilder app)
    {
        foreach (var module in app.ServiceProvider.GetServices<IEndpointModule>()) module.Map(app);
        return app;
    }
    public static TBuilder AsPublicContract<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.AllowAnonymous().WithMetadata(new PublicContractMetadata()); return builder;
    }
    public static TBuilder AsPublicIdentity<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.AllowAnonymous().WithMetadata(new PublicIdentityMetadata()); return builder;
    }
    public static RouteHandlerBuilder InUserScope(this RouteHandlerBuilder builder) => builder.RequireAuthorization().WithMetadata(new DataScopeMetadata("user"));
    public static Guid UserId(this ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) && id != Guid.Empty ? id : throw new BadHttpRequestException("Invalid user context.", 401);
    public static bool IsSystemAdmin(this ClaimsPrincipal user) => user.HasClaim("system_admin", "true") && user.HasClaim("permissions", "apps.manage.all");

    public static IServiceCollection AddSorteBearer(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<BasicAttemptLimiter>();
        services.AddScoped<IBasicCredentialVerifier, RemoteBasicCredentialVerifier>();
        services.AddHttpClient("identity-basic", client => client.Timeout = TimeSpan.FromSeconds(3));
        services.AddAuthentication("Sorte").AddPolicyScheme("Sorte", "Bearer or integration Basic", options =>
        {
            options.ForwardDefaultSelector = context => context.Request.Headers.Authorization.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)
                ? BasicAuthenticationHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme;
        }).AddScheme<AuthenticationSchemeOptions, BasicAuthenticationHandler>(BasicAuthenticationHandler.SchemeName, _ => { })
        .AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.SaveToken = false;
            options.MetadataAddress = config["Identity:MetadataAddress"] ?? "";
            options.RequireHttpsMetadata = true;
            options.BackchannelTimeout = TimeSpan.FromSeconds(3);
            options.TokenValidationParameters = new()
            {
                ValidateIssuer = true, ValidIssuer = "https://identity.sorte.local",
                ValidateAudience = true, ValidAudience = "sorte-platform",
                ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
                ValidateIssuerSigningKey = true, ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256], ClockSkew = TimeSpan.FromSeconds(15),
                NameClaimType = "name", RoleClaimType = "role"
            };
        });
        // Every data route opts into authorization through a scoped convention;
        // architecture tests enforce this. Keep routing's anonymous 404/415 results intact.
        services.AddAuthorization();
        return services;
    }
}
