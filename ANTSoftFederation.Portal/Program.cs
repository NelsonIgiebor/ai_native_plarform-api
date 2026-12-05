 
using SorteFederation.Portal;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Host.UseSorteFederationLogging();
builder.AddApplicationServices();
builder.Services.AddProblemDetails();

builder.Services.AddHttpClient("portal", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddSingleton<ApiPerformanceMetrics>();

// Stdio owns the process lifetime and is intended for a console MCP host.
// Aspire runs this project as an HTTP API without an interactive stdin stream.

if (builder.Configuration.GetValue<bool>("Mcp:EnableStdioTransport"))
    builder.Services.AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly();

// builder.AddOllamaApiClient("ollama-qwen3-embedding").AddEmbeddingGenerator();
 
builder.Services.AddSpaStaticFiles(configuration =>
{
    configuration.RootPath = "wwwroot";
});

var app = builder.Build();

ApiVersionSet apiVersionSet = app.NewApiVersionSet()
                                 .HasApiVersion(new ApiVersion(1))
                                 .ReportApiVersions()
                                 .Build();

RouteGroupBuilder versionedGrp = app.MapGroup("api/v{version:apiVersion}")
                                    .WithApiVersionSet(apiVersionSet);

versionedGrp.AddEndpointFilter(async (context, next) =>
{
    var http = context.HttpContext;
    var method = http.Request.Method;
    var path = http.Request.Path.Value ?? string.Empty;
    var isSafeMethod = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);
    var isLoginRequest = path.EndsWith("/auth/login", StringComparison.OrdinalIgnoreCase);
    var usesCookieAuthentication = http.Request.Cookies.ContainsKey(SsoTokenCookie.Name)
        && string.IsNullOrWhiteSpace(http.Request.Headers["Authorization"]);
    // Login authenticates with the submitted credentials, not the existing SSO cookie.
    // Ignore a stale cookie here so it cannot block a fresh sign-in with a CSRF 400.
    if (!isSafeMethod && usesCookieAuthentication && !isLoginRequest)
    {
        var csrfCookie = http.Request.Cookies["XSRF-TOKEN"];
        var csrfHeader = http.Request.Headers["X-XSRF-TOKEN"].ToString();
        if (string.IsNullOrEmpty(csrfCookie) || string.IsNullOrEmpty(csrfHeader)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(csrfCookie), Encoding.UTF8.GetBytes(csrfHeader)))
            return Results.StatusCode(StatusCodes.Status400BadRequest);
    }

    var mustChangePassword = string.Equals(http.User.FindFirstValue("must_change_password"), "true", StringComparison.OrdinalIgnoreCase);
    var allowedDuringPasswordChange = path.EndsWith("/auth/change-password", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith("/auth/me", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith("/auth/logout", StringComparison.OrdinalIgnoreCase);
    if (mustChangePassword && !isLoginRequest && !allowedDuringPasswordChange)
        return Results.Forbid();
    return await next(context);
});

versionedGrp.MapAuthEndpoints();
versionedGrp.MapAddonManifestEndpoints();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else app.UseHsts();

// Authorization boundaries are identical in development and production.
app.MapEndpoints(versionedGrp);

var scalarApi = app.MapScalarApiReference(o =>
{
    o.DarkMode = true;
    o.WithTitle("uppa API Docs");
    o.WithTitle("uppa API Documentation")
               .WithTheme(ScalarTheme.Purple)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };
});


app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("uppaPolicy");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.UseStaticFiles();
app.MapDefaultEndpoints();
var openApi = app.MapOpenApi().CacheOutput();
if (!app.Environment.IsDevelopment())
{
    scalarApi.RequireAuthorization();
    openApi.RequireAuthorization();
}

app.MapLogLevelHandler().RequireAuthorization("SystemAdmin").AddEndpointFilter((context, next) =>
{
    var http = context.HttpContext;
    var cookieOnly = http.Request.Cookies.ContainsKey(SsoTokenCookie.Name)
        && string.IsNullOrWhiteSpace(http.Request.Headers["Authorization"]);
    if (cookieOnly)
        return ValueTask.FromResult<object?>(Results.StatusCode(StatusCodes.Status400BadRequest));
    return next(context);
});

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

await using (var scope = app.Services.CreateAsyncScope())
{
    var masterDb = scope.ServiceProvider.GetRequiredService<UppaPortalDbContext>();
    await masterDb.Database.MigrateAsync();

    await MasterSeed.SeedAsync(
        masterDb,
        scope.ServiceProvider.GetRequiredService<ISecurityService>(),
        scope.ServiceProvider,
        scope.ServiceProvider.GetRequiredService<ILogger<Program>>(),
        CancellationToken.None);
}
 
app.UseSpa(spa =>
{
    spa.ApplicationBuilder.UseStaticFiles();
    spa.Options.SourcePath = "wwwroot"; 
});

app.Run();
