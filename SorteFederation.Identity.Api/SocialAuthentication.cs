
namespace SorteFederation.Identity.Api;

public static class SocialAuthentication
{
    private const string GrantCookie = "__Host-sorte-external";
    private const string StartCookie = "__Host-sorte-external-start";
    public sealed record PrepareSocial(string CaptchaToken);
    private const string Sink = "ExternalSink";
    public static readonly string[] Providers = ["google", "github", "apple"];
    public static bool Enabled(IConfiguration config, string provider) => Providers.Contains(provider) &&
        Uri.TryCreate(config["Identity:PublicOrigin"], UriKind.Absolute, out var origin) && origin.Scheme == "https" &&
        !string.IsNullOrWhiteSpace(config[$"Identity:Social:{provider}:ClientId"]) && !string.IsNullOrWhiteSpace(config[$"Identity:Social:{provider}:ClientSecret"]);
    public static void AddSocialAuthentication(this IServiceCollection services, IConfiguration config)
    {
        var auth = services.AddAuthentication().AddCookie(Sink, options => { options.Cookie.Name = "__Host-sorte-unused-external"; options.Cookie.SecurePolicy = CookieSecurePolicy.Always; });
        foreach (var provider in new[] { "google", "apple" })
        {
            if (!Enabled(config, provider)) continue;
            var name = provider;
            auth.AddOpenIdConnect(name, options =>
            {
                options.Authority = name == "google" ? "https://accounts.google.com" : "https://appleid.apple.com";
                options.ClientId = config[$"Identity:Social:{name}:ClientId"]!; options.ClientSecret = config[$"Identity:Social:{name}:ClientSecret"]!;
                options.SignInScheme = Sink; options.CallbackPath = $"/api/v1/auth/external/{name}/callback";
                options.ResponseType = "code"; options.ResponseMode = "form_post"; options.UsePkce = true; options.MapInboundClaims = false; options.SaveTokens = false;
                options.Scope.Clear(); options.Scope.Add("openid"); options.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(5);
                options.Events = new OpenIdConnectEvents
                {
                    OnTicketReceived = async context => { await Grant(context.HttpContext, name, context.Principal?.FindFirstValue("sub")); context.HandleResponse(); },
                    OnRemoteFailure = context => { context.HandleResponse(); context.Response.Redirect("/sign-in?externalError=1"); return Task.CompletedTask; }
                };
            });
        }
        if (Enabled(config, "github")) auth.AddOAuth("github", options =>
        {
            options.SignInScheme = Sink; options.ClientId = config["Identity:Social:github:ClientId"]!; options.ClientSecret = config["Identity:Social:github:ClientSecret"]!;
            options.CallbackPath = "/api/v1/auth/external/github/callback"; options.AuthorizationEndpoint = "https://github.com/login/oauth/authorize"; options.TokenEndpoint = "https://github.com/login/oauth/access_token"; options.UserInformationEndpoint = "https://api.github.com/user";
            options.UsePkce = true; options.SaveTokens = false; options.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(5);
            options.Events = new OAuthEvents
            {
                OnCreatingTicket = async context =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, context.Options.UserInformationEndpoint);
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken); request.Headers.UserAgent.ParseAdd("SorteBuilder/1.0"); request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted); response.EnsureSuccessStatusCode();
                    using var profile = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(), cancellationToken: context.HttpContext.RequestAborted);
                    var id = profile.RootElement.GetProperty("id").GetInt64(); if (id <= 0) throw new InvalidOperationException("Invalid provider identity.");
                    context.Identity!.AddClaim(new Claim("sub", id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                },
                OnTicketReceived = async context => { await Grant(context.HttpContext, "github", context.Principal?.FindFirstValue("sub")); context.HandleResponse(); },
                OnRemoteFailure = context => { context.HandleResponse(); context.Response.Redirect("/sign-in?externalError=1"); return Task.CompletedTask; }
            };
        });
    }
    private static async Task Grant(HttpContext http, string provider, string? subject)
    {
        if (string.IsNullOrEmpty(subject)) { http.Response.Redirect("/sign-in?externalError=1"); return; }
        var accounts = http.RequestServices.GetRequiredService<AccountService>();
        var token = await accounts.CreateExternalGrantAsync(provider, subject, http.RequestAborted);
        http.Response.Cookies.Append(GrantCookie, token, new() { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromMinutes(5), IsEssential = true });
        http.Response.Headers.CacheControl = "no-store"; http.Response.Redirect("/sign-in?external=1");
    }
    public static void MapSocialAuthentication(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/auth/external").WithTags("Social identity").RequireRateLimiting("identity");

        group.MapGet("/providers", (IConfiguration config) => Results.Ok(Providers.Select(id => new { id, enabled = Enabled(config, id) }))).AsPublicIdentity();

        group.MapPost("/{provider}/prepare", async (string provider, PrepareSocial request, IConfiguration config, HumanVerification human, AccountService accounts, HttpContext http, CancellationToken ct) =>
        {
            if (!Enabled(config, provider)) return Results.Problem(statusCode: 503, title: "This sign-in provider has not been configured.");
            /* reCAPTCHA temporarily paused: await human.VerifyAsync(request.CaptchaToken,ct); */
            var token = await accounts.CreateExternalGrantAsync(provider, "__sorte_start__", ct);
            http.Response.Cookies.Append(StartCookie, token, new() { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromMinutes(2), IsEssential = true });
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { url = $"/api/v1/auth/external/{provider}/start" });
        }).AsPublicIdentity();

        group.MapGet("/{provider}/start", async (string provider, IConfiguration config, AccountService accounts, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!Enabled(config, provider)) return Results.Problem(statusCode: 503, title: "This sign-in provider has not been configured.");
            await accounts.ConsumeExternalStartAsync(http.Request.Cookies[StartCookie] ?? "", provider, ct);
            http.Response.Cookies.Delete(StartCookie, new() { Secure = true, HttpOnly = true, Path = "/" });
            return Enabled(config, provider) ? Results.Challenge(new AuthenticationProperties { RedirectUri = "/sign-in?external=1" }, [provider]) : Results.Problem(statusCode: 503, title: "This sign-in provider has not been configured.");
        }).AsPublicIdentity();

        group.MapPost("/complete", async (ExternalProof proof, AccountService accounts, HumanVerification human, HttpContext http, CancellationToken ct) =>
        {
            if (http.Request.Headers["X-Sorte-CSRF"] != "1") return Results.BadRequest();
            /* reCAPTCHA temporarily paused: if(!string.IsNullOrWhiteSpace(proof.Username))await human.VerifyAsync(proof.CaptchaToken,ct); */
            var result = await accounts.CompleteExternalAsync(http.Request.Cookies[GrantCookie] ?? "", proof, ct);
            http.Response.Cookies.Delete(GrantCookie, new() { Secure = true, HttpOnly = true, Path = "/" });
            return AccountEndpoints.CompleteLogin(result, http);
        }).AsPublicIdentity();
    }
}

