using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace SorteFederation.ApiDefaults;

public sealed record BasicIdentity(ClaimsPrincipal Principal, string AccessToken);
public sealed class BasicVerificationUnavailableException(int statusCode) : Exception("Identity verification is temporarily unavailable.")
{ public int StatusCode { get; } = statusCode; }
public interface IBasicCredentialVerifier
{
    Task<BasicIdentity?> VerifyAsync(string username, string secret, CancellationToken ct);
}

public sealed class BasicAttemptLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<HttpContext> limiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    public ValueTask<RateLimitLease> AcquireAsync(HttpContext context) => limiter.AcquireAsync(context, 1, context.RequestAborted);
    public void Dispose() => limiter.Dispose();
}

public sealed class BasicAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, IBasicCredentialVerifier verifier, BasicAttemptLimiter limiter)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Basic";
    public const string AccessTokenItem = "Sorte.IntegrationAccessToken";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        if (!Request.IsHttps || Request.Headers.TryGetValue("X-Forwarded-Proto",out var originalScheme) && !string.Equals(originalScheme.ToString(),"https",StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.Fail("Basic authentication requires HTTPS.");
        using var lease = await limiter.AcquireAsync(Context);
        if (!lease.IsAcquired) { Context.Items["Sorte.BasicRateLimited"] = true; return AuthenticateResult.Fail("Too many authentication attempts."); }
        if (header.Length > 1024) return AuthenticateResult.Fail("Invalid integration credentials.");
        try
        {
            var decoded = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(header[6..].Trim()));
            var separator = decoded.IndexOf(':');
            if (separator <= 0 || separator == decoded.Length - 1) return AuthenticateResult.Fail("Invalid integration credentials.");
            var identity = await verifier.VerifyAsync(decoded[..separator], decoded[(separator + 1)..], Context.RequestAborted);
            if (identity is null) return AuthenticateResult.Fail("Invalid integration credentials.");
            Context.Items[AccessTokenItem] = identity.AccessToken;
            return AuthenticateResult.Success(new AuthenticationTicket(identity.Principal, SchemeName));
        }
        catch (Exception exception) when (exception is FormatException or DecoderFallbackException)
        { return AuthenticateResult.Fail("Invalid integration credentials."); }
        catch (BasicVerificationUnavailableException exception)
        {
            Context.Items["Sorte.BasicDependencyStatus"] = exception.StatusCode;
            return AuthenticateResult.Fail("Identity verification is temporarily unavailable.");
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException && !Context.RequestAborted.IsCancellationRequested)
        {
            Context.Items["Sorte.BasicDependencyUnavailable"] = true;
            return AuthenticateResult.Fail("Identity verification is unavailable.");
        }
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Items["Sorte.BasicDependencyStatus"] is int status)
        { Response.StatusCode = status; Response.Headers.RetryAfter = "3"; return Task.CompletedTask; }
        if (Context.Items.ContainsKey("Sorte.BasicDependencyUnavailable"))
        {
            Response.StatusCode = 503; Response.Headers.RetryAfter = "3"; return Task.CompletedTask;
        }
        Response.StatusCode = Context.Items.ContainsKey("Sorte.BasicRateLimited") ? 429 : 401;
        Response.Headers.WWWAuthenticate = "Basic realm=\"Sorte integrations\", charset=\"UTF-8\"";
        return Task.CompletedTask;
    }
}

// Other services exchange the Basic credential at Identity, then verify the returned
// JWT locally. They never receive database access and never cache integration secrets.
public sealed class RemoteBasicCredentialVerifier(IHttpClientFactory clients, IConfiguration config,
    IOptionsMonitor<JwtBearerOptions> bearerOptions) : IBasicCredentialVerifier
{
    public async Task<BasicIdentity?> VerifyAsync(string username, string secret, CancellationToken ct)
    {
        if (!Uri.TryCreate(config["Identity:MetadataAddress"], UriKind.Absolute, out var metadata) || metadata.Scheme != "https") return null;
        var endpoint = new Uri(metadata, "/api/v1/auth/basic/token");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{secret}")));
        using var response = await clients.CreateClient("identity-basic").SendAsync(request, ct);
        if ((int)response.StatusCode == 429) throw new BasicVerificationUnavailableException(429);
        if ((int)response.StatusCode >= 500) throw new BasicVerificationUnavailableException(503);
        if (!response.IsSuccessStatusCode) return null;
        var body = await response.Content.ReadFromJsonAsync<IntegrationTokenResponse>(ct);
        if (string.IsNullOrEmpty(body?.AccessToken)) return null;
        var options = bearerOptions.Get(JwtBearerDefaults.AuthenticationScheme);
        var parameters = options.TokenValidationParameters.Clone();
        if (options.ConfigurationManager is not null)
        {
            var discovery = await options.ConfigurationManager.GetConfigurationAsync(ct);
            parameters.IssuerSigningKeys = discovery.SigningKeys;
        }
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(body.AccessToken, parameters);
        if (!result.IsValid) return null;
        var principal = new ClaimsPrincipal(new ClaimsIdentity(result.ClaimsIdentity.Claims, BasicAuthenticationHandler.SchemeName, "name", "role"));
        return new(principal, body.AccessToken);
    }
    private sealed record IntegrationTokenResponse(string AccessToken);
}
