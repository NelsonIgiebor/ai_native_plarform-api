

namespace SorteFederation.Identity.Api;

public sealed class AccountEndpoints : IEndpointModule
{
    public const string RefreshCookie = "__Host-sorte-refresh";
    public void Map(IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("Identity").RequireRateLimiting("identity");

        auth.MapGet("/human-verification", (HumanVerification human) => Results.Ok(new { siteKey = human.Configured ? human.SiteKey : null, required = false /* temporarily paused; restore true when re-enabling */})).AsPublicIdentity();

        auth.MapPost("/basic/token", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new AccessTokenResponse((string)http.Items[BasicAuthenticationHandler.AccessTokenItem]!));
        }).RequireAuthorization(policy => policy.AddAuthenticationSchemes(BasicAuthenticationHandler.SchemeName).RequireAuthenticatedUser())
            .WithMetadata(new DataScopeMetadata("integration")).Produces<AccessTokenResponse>().ProducesProblem(401);

        auth.MapPost("/signup", async (IndividualSignup request, AccountService accounts, HttpContext http, CancellationToken ct) =>
            CompleteLogin(await accounts.SignupAsync(request, ct), http)).RequireRateLimiting("signup").AsPublicIdentity();

        auth.MapPost("/login", async (LoginRequest request, AccountService accounts, HumanVerification human, HttpContext http, CancellationToken ct) =>
            {/* reCAPTCHA temporarily paused: await human.VerifyAsync(request.CaptchaToken,ct); */ return CompleteLogin(await accounts.LoginAsync(request, ct), http); })
            .Produces<AccessTokenResponse>().Produces<TwoFactorChallengeResponse>(202).ProducesProblem(401).AsPublicIdentity();

        auth.MapPost("/mfa/verify", async (MfaLoginRequest request, AccountService accounts, HttpContext http, CancellationToken ct) =>
            CompleteLogin(await accounts.CompleteMfaAsync(request, ct), http)).Produces<AccessTokenResponse>().ProducesProblem(401).AsPublicIdentity();

        auth.MapPost("/token/refresh", async (AccountService accounts, HttpContext http, CancellationToken ct) =>
        {
            RequireCsrfHeader(http);
            try { return CompleteLogin(await accounts.RefreshAsync(http.Request.Cookies[RefreshCookie] ?? "", ct), http); }
            catch (IdentityFailure) { http.Response.Cookies.Delete(RefreshCookie, CookieOptions()); throw; }
        }).Produces<AccessTokenResponse>().ProducesProblem(401).AsPublicIdentity();

        auth.MapPost("/logout", async (AccountService accounts, HttpContext http, CancellationToken ct) =>
        {
            RequireCsrfHeader(http); await accounts.LogoutAsync(http.Request.Cookies[RefreshCookie], ct);
            http.Response.Cookies.Delete(RefreshCookie, CookieOptions()); return Results.NoContent();
        }).AsPublicIdentity();

        auth.MapPost("/password/change", async (ChangePasswordRequest request, AccountService accounts, ClaimsPrincipal user, CancellationToken ct) =>
        { await accounts.ChangePasswordAsync(user.UserId(), request, ct); return Results.NoContent(); }).InUserScope();

        auth.MapPost("/mfa/totp/enroll", async (PasswordProof request, AccountService accounts, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(await accounts.EnrollAsync(user.UserId(), request, ct))).InUserScope();

        auth.MapPost("/mfa/totp/enable", async (CodeRequest request, AccountService accounts, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new { recoveryCodes = await accounts.EnableAsync(user.UserId(), request.Code, ct) })).InUserScope();

        auth.MapPost("/mfa/recovery-codes", async (MfaProof request, AccountService accounts, ClaimsPrincipal user, CancellationToken ct) =>
            Results.Ok(new { recoveryCodes = await accounts.RegenerateRecoveryAsync(user.UserId(), request, ct) })).InUserScope();

        auth.MapPost("/mfa/totp/disable", async (MfaProof request, AccountService accounts, ClaimsPrincipal user, CancellationToken ct) =>
        { await accounts.DisableMfaAsync(user.UserId(), request, ct); return Results.NoContent(); }).InUserScope();

        app.MapGet("/api/v1/.well-known/jwks.json", (TokenIssuer tokens) => Results.Ok(tokens.Jwks())).AsPublicIdentity();

        app.MapGet("/api/v1/.well-known/openid-configuration", (HttpRequest request, IConfiguration configuration) =>
        {
            var origin = request.Headers["X-Sorte-Public-Discovery"] == "true" && Uri.TryCreate(configuration["Identity:PublicOrigin"], UriKind.Absolute, out var configured) && configured.Scheme == "https"
                ? configured.GetLeftPart(UriPartial.Authority) : $"{request.Scheme}://{request.Host}";
            return Results.Ok(new { issuer = TokenIssuer.Issuer, jwks_uri = origin + "/api/v1/.well-known/jwks.json", id_token_signing_alg_values_supported = new[] { "ES256" } });
        }).AsPublicIdentity();

        app.MapGet("/api/v1/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            id = user.UserId(),
            username = user.FindFirstValue("preferred_username"),
            accountKind = user.FindFirstValue("account_kind"),
            tenantId = user.FindFirstValue("tenant_id"),
            isSystemAdmin = user.IsSystemAdmin(),
            isTenantAdmin = user.HasClaim("tenant_admin", "true"),
            twoFactorEnabled = user.HasClaim("mfa_enabled", "true"),
            permissions = user.FindAll("permissions").Select(x => x.Value).ToArray()
        })).InUserScope();
    }

    internal static IResult CompleteLogin(LoginResult result, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
        if (result.RequiresTwoFactor)
        {
            http.Response.Cookies.Delete(RefreshCookie, CookieOptions());
            return Results.Json(new TwoFactorChallengeResponse(true, result.ChallengeToken!), statusCode: 202);
        }
        http.Response.Cookies.Append(RefreshCookie, result.RefreshToken!, CookieOptions());
        return Results.Ok(result.Tokens);
    }
    private static CookieOptions CookieOptions() => new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromDays(30), IsEssential = true };
    private static void RequireCsrfHeader(HttpContext http)
    {
        if (http.Request.Headers["X-Sorte-CSRF"] != "1") throw new IdentityFailure(400, "The X-Sorte-CSRF header is required.");
    }
}




