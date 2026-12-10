 
using UppaFederation.Portal;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Host.UseUppaFederationLogging();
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

versionedGrp.MapGet("/dashboard/overview", async (ClaimsPrincipal user, UppaPortalDbContext db, CancellationToken token) =>
{
    if (!RoleNames.IsSuperAdmin(user)) return Results.Forbid();

    var now = DateTimeOffset.UtcNow;
    var firstMonth = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(-5);
    var companyQuery = db.Companies.AsNoTracking().Where(company => company.RecordState != RecordState.Deleted);
    var userQuery = db.Users.AsNoTracking().Where(account => account.RecordState != RecordState.Deleted);
    var applicationQuery = db.ProjectApplications.AsNoTracking().Where(application => application.RecordState != RecordState.Deleted);
    var subscriptionQuery = db.TenantSubscriptions.AsNoTracking();

    var companyDates = await companyQuery.Where(company => company.CreatedAt >= firstMonth)
        .Select(company => company.CreatedAt).ToListAsync(token);
    var userDates = await userQuery.Where(account => account.CreatedAt >= firstMonth)
        .Select(account => account.CreatedAt).ToListAsync(token);
    var applicationDates = await applicationQuery.Where(application => application.CreatedAt >= firstMonth)
        .Select(application => application.CreatedAt).ToListAsync(token);

    var months = Enumerable.Range(0, 6).Select(offset => firstMonth.AddMonths(offset)).ToArray();
    static object ToMonthSeries(DateTimeOffset[] months, List<DateTimeOffset> dates) => months.Select(month => new
    {
        month = month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
        count = dates.Count(date => date.Year == month.Year && date.Month == month.Month)
    }).ToArray();

    var subscriptionStatuses = await subscriptionQuery.GroupBy(subscription => subscription.Status)
        .Select(group => new { status = group.Key.ToString(), count = group.Count() }).ToListAsync(token);
    var recentCompanies = await companyQuery.OrderByDescending(company => company.CreatedAt).Take(6)
        .Select(company => new { company.Id, company.Name, company.CreatedAt, company.RecordState })
        .ToListAsync(token);
    var builderTenantMetrics = await db.BuilderTenantMetricsProjections.AsNoTracking()
        .OrderByDescending(metrics => metrics.ApplicationsTotal + metrics.UsersTotal)
        .Select(metrics => new
        {
            metrics.TenantId, metrics.ApplicationsTotal, metrics.ApplicationsActive, metrics.ApplicationsPassive,
            metrics.ApplicationsPublished, metrics.ApplicationsDraft, metrics.ApplicationsArchived,
            metrics.UsersTotal, metrics.UsersActive, metrics.UsersInactive, metrics.UpdatedAt
        }).ToListAsync(token);
    var builderTenantIds = builderTenantMetrics.Select(metrics => metrics.TenantId).ToArray();
    var builderTenantNames = await db.Companies.AsNoTracking()
        .Where(company => builderTenantIds.Contains(company.Id))
        .ToDictionaryAsync(company => company.Id, company => company.Name, token);

    return Results.Ok(new
    {
        generatedAt = now,
        totals = new
        {
            companies = await companyQuery.CountAsync(token),
            activeCompanies = await companyQuery.CountAsync(company => company.RecordState == RecordState.Active, token),
            users = await userQuery.CountAsync(token),
            unlockedUsers = await userQuery.CountAsync(account => account.IsLockedOut != true, token),
            applications = await applicationQuery.CountAsync(token),
            activeApplications = await applicationQuery.CountAsync(application => application.RecordState == RecordState.Active, token),
            subscriptions = await subscriptionQuery.CountAsync(token),
            activeSubscriptions = await subscriptionQuery.CountAsync(subscription => subscription.Status == TenantSubscriptionStatus.Active, token)
        },
        subscriptionStatuses,
        builderMetrics = new
        {
            tenants = builderTenantMetrics.Select(metrics => new
            {
                metrics.TenantId,
                tenantName = builderTenantNames.GetValueOrDefault(metrics.TenantId, metrics.TenantId.ToString()),
                metrics.ApplicationsTotal, metrics.ApplicationsActive, metrics.ApplicationsPassive,
                metrics.ApplicationsPublished, metrics.ApplicationsDraft, metrics.ApplicationsArchived,
                metrics.UsersTotal, metrics.UsersActive, metrics.UsersInactive, metrics.UpdatedAt
            }).ToArray(),
            totals = new
            {
                applications = builderTenantMetrics.Sum(metrics => metrics.ApplicationsTotal),
                activeApplications = builderTenantMetrics.Sum(metrics => metrics.ApplicationsActive),
                passiveApplications = builderTenantMetrics.Sum(metrics => metrics.ApplicationsPassive),
                publishedApplications = builderTenantMetrics.Sum(metrics => metrics.ApplicationsPublished),
                draftApplications = builderTenantMetrics.Sum(metrics => metrics.ApplicationsDraft),
                archivedApplications = builderTenantMetrics.Sum(metrics => metrics.ApplicationsArchived),
                tenantUsers = builderTenantMetrics.Sum(metrics => metrics.UsersTotal),
                activeTenantUsers = builderTenantMetrics.Sum(metrics => metrics.UsersActive),
                inactiveTenantUsers = builderTenantMetrics.Sum(metrics => metrics.UsersInactive)
            }
        },
        trends = new
        {
            companies = ToMonthSeries(months, companyDates),
            users = ToMonthSeries(months, userDates),
            applications = ToMonthSeries(months, applicationDates)
        },
        recentCompanies
    });
}).RequireAuthorization().WithName("GetPortalDashboardOverview").WithTags("Dashboard");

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
