
using SorteFederation.Builders;
using Hangfire.PostgreSql;

var builder = WebApplication.CreateBuilder(args);
var gatewayPublicUrl = builder.Configuration["Gateway:PublicUrl"];
if (string.IsNullOrWhiteSpace(gatewayPublicUrl) && builder.Environment.IsDevelopment())
    gatewayPublicUrl = "http://localhost:11000";

builder.AddServiceDefaults();

builder.Services.AddOpenApi();
builder.AddApplicationServices();
builder.Services.AddSingleton<PlatformPluginRegistry>();
builder.Services.AddProblemDetails();
builder.Services.AddEndPoints(typeof(Program).Assembly);

builder.Host.UseANTLogging();
builder.Services.AddHttpClient("builders-connectors", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddSingleton<ITemplateCatalogEventBus, RabbitMqTemplateCatalogEventBus>();
builder.Services.AddHostedService<DesignerStudioTemplateReleaseSubscriber>();

//builder.Services.AddHealthChecks().AddDbContextCheck<BuilderDbContext>();

/*
var jwtKey = builder.Configuration["Auth:Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("Auth:Jwt:Key must be configured with at least 32 characters.");


var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200", "http://localhost:4201"];
 
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("builders-api", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("tenant_id")?.Value
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 300,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("builders-ai", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst("tenant_id")?.Value
            ?? context.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});
builder.Services.AddHttpClient("builders-connectors", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddDbContext<BuilderDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("SortePlatformBuilderDb2027")
        ?? builder.Configuration.GetConnectionString("builders-db")
        ?? builder.Configuration.GetConnectionString("ANTPortalDb") ?? throw new InvalidOperationException("Aspire PostgreSQL connection 'ANTPortalDb' is required."),
        npgsql => npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));

builder.Services.AddDbContext<TenantRuntimeDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("SortePlatformBuilderDb2027")
        ?? builder.Configuration.GetConnectionString("builders-db")
        ?? builder.Configuration.GetConnectionString("ANTPortalDb") ?? throw new InvalidOperationException("Aspire PostgreSQL connection 'ANTPortalDb' is required."),
        npgsql => npgsql.MigrationsAssembly(typeof(TenantRuntimeDbContext).Assembly.FullName)
            .UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));
*/

var spaRoot = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
if (!File.Exists(Path.Combine(spaRoot, "index.html")))
{
    var outputSpaRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    if (File.Exists(Path.Combine(outputSpaRoot, "index.html")))
        spaRoot = outputSpaRoot;
}

builder.WebHost.UseWebRoot(spaRoot);

var hangfireConnection = builder.Configuration.GetConnectionString("SortePlatformBuilderDb2027")
    ?? builder.Configuration.GetConnectionString("builders-db")
    ?? builder.Configuration.GetConnectionString("ANTPortalDb")
    ?? throw new InvalidOperationException("Aspire PostgreSQL connection for Builder scheduled jobs is required.");
builder.Services.AddHangfire(configuration => configuration
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(hangfireConnection),
        new PostgreSqlStorageOptions { SchemaName = "hangfire" }));
builder.Services.AddHangfireServer(options => options.SchedulePollingInterval = TimeSpan.FromSeconds(5));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
    var exception = feature?.Error;
    if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
    {
        context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        return;
    }
    var status = exception switch
    {
        UnauthorizedAccessException => StatusCodes.Status403Forbidden,
        KeyNotFoundException => StatusCodes.Status404NotFound,
        ArgumentException => StatusCodes.Status400BadRequest,
        DbUpdateConcurrencyException => StatusCodes.Status409Conflict,
        InvalidOperationException => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status500InternalServerError
    };
    context.Response.StatusCode = status;
    context.Response.ContentType = "application/problem+json";
    await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
    {
        Status = status,
        Title = status switch
        {
            StatusCodes.Status400BadRequest => "Request validation failed.",
            StatusCodes.Status403Forbidden => "You are not authorized to perform this operation.",
            StatusCodes.Status404NotFound => "The requested resource was not found.",
            StatusCodes.Status409Conflict => "The request conflicts with the current resource state.",
            _ => "An unexpected server error occurred."
        },
        Detail = app.Environment.IsDevelopment() ? exception?.Message : null,
        Instance = context.Request.Path
    });
}));

/*app.MapHub<AntChatHub>("/antsoftChatHub", options =>
{
    options.AllowStatefulReconnects = true;
    options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling | HttpTransportType.ServerSentEvents;
});*/

app.UseHttpsRedirection();

app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.Request.Path.Value?.Equals("/config/gateway.json", StringComparison.OrdinalIgnoreCase) == true)
    {
        object? publishedApplication = null;
        var baseDomain = (builder.Configuration["Builder:Hosting:BaseDomain"] ?? "sortebilisim.com")
            .Trim().Trim('.').ToLowerInvariant();
        var publishedHost = context.Request.Headers["X-Sorte-Published-Host"].FirstOrDefault()?.Trim().TrimEnd('.').ToLowerInvariant();
        var validBaseDomain = System.Text.RegularExpressions.Regex.IsMatch(baseDomain,
            @"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z");
        if (validBaseDomain && !string.IsNullOrWhiteSpace(publishedHost) &&
            publishedHost.EndsWith("." + baseDomain, StringComparison.Ordinal) &&
            publishedHost[..^(baseDomain.Length + 1)].Length is > 0 and <= 63 &&
            !publishedHost[..^(baseDomain.Length + 1)].Contains('.') &&
            System.Text.RegularExpressions.Regex.IsMatch(publishedHost[..^(baseDomain.Length + 1)],
                @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z"))
        {
            var slug = publishedHost[..^(baseDomain.Length + 1)];
            var db = context.RequestServices.GetRequiredService<BuilderDbContext>();
            var candidateApps = await db.Applications.IgnoreQueryFilters().AsNoTracking()
                .Where(app => app.Status == DefinitionStatus.Published && app.RecordState == RecordState.Active && app.Slugs != null)
                .Select(app => new { app.Id, app.TenantId, app.Slugs })
                .ToListAsync(context.RequestAborted);
            var matchingApps = candidateApps.Where(app =>
                app.Slugs!.Any(value => string.Equals(value, slug, StringComparison.OrdinalIgnoreCase))).Take(2).ToArray();
            var publishedApp = matchingApps.Length == 1 ? matchingApps[0] : null;
            if (publishedApp is not null)
            {
                var screens = await db.ApplicationScreens.IgnoreQueryFilters().AsNoTracking()
                    .Where(screen => screen.TenantId == publishedApp.TenantId && screen.ApplicationId == publishedApp.Id && screen.RecordState == RecordState.Active)
                    .Select(screen => new { screen.Key, screen.CreatedAt })
                    .ToListAsync(context.RequestAborted);
                var menus = await db.ApplicationMenuItems.IgnoreQueryFilters().AsNoTracking()
                    .Where(menu => menu.TenantId == publishedApp.TenantId && menu.ApplicationId == publishedApp.Id && menu.Visible && menu.RecordState == RecordState.Active)
                    .OrderBy(menu => menu.SortOrder).ThenBy(menu => menu.Key)
                    .Select(menu => new { menu.Key, menu.Route, menu.SortOrder })
                    .ToListAsync(context.RequestAborted);
                var screenKeys = screens.Select(screen => screen.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var startScreenKey = menus
                    .Where(menu => menu.Route == $"/builder/applications/{publishedApp.Id}/screens/{menu.Key}" && screenKeys.Contains(menu.Key))
                    .Select(menu => menu.Key).FirstOrDefault()
                    ?? screens.OrderBy(screen => screen.CreatedAt).Select(screen => screen.Key).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(startScreenKey))
                    publishedApplication = new { tenantId = publishedApp.TenantId, applicationId = publishedApp.Id, startScreenKey };
            }
        }

        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsJsonAsync(new
        {
            gatewayApiBaseUrl = publishedApplication is not null || string.IsNullOrWhiteSpace(gatewayPublicUrl)
                ? "/"
                : gatewayPublicUrl,
            designerStudioUrl = "/designer-studio-app/",
            blobUrl = "/designer-studio-app/",
            publishedAppsBaseDomain = baseDomain,
            publishedApplication
        }, cancellationToken: context.RequestAborted);
        return;
    }

    await next();
});
app.UseStaticFiles();
app.UseCors("SortePolicy");

app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        Guid.TryParse(context.Request.RouteValues["applicationId"]?.ToString(), out var applicationId) &&
        !(HttpMethods.IsGet(context.Request.Method) && context.Request.Path.Value!.EndsWith("/published", StringComparison.OrdinalIgnoreCase)))
    {
        var db = context.RequestServices.GetRequiredService<BuilderDbContext>();
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId, context.RequestAborted);
        if (application is null) { context.Response.StatusCode = 404; return; }
        if (await db.ApplicationDeletionRequests.AsNoTracking().AnyAsync(x => x.ApplicationId == applicationId && x.Status == ApplicationDeletionRequestStatus.Pending, context.RequestAborted))
        {
            context.Response.StatusCode = 423;
            await context.Response.WriteAsync("This application is locked while its deletion request is pending approval.", context.RequestAborted);
            return;
        }
        var allowed = HttpMethods.IsGet(context.Request.Method)
            ? ApplicationEditingPolicy.CanView(context.User, application)
            : ApplicationEditingPolicy.CanEdit(context.User, application);
        if (ApplicationEditingPolicy.HasWorkspaceRole(context.User, "BuilderViewer") && !HttpMethods.IsGet(context.Request.Method))
            allowed = false;
        if (!allowed) { context.Response.StatusCode = 403; return; }
    }
    await next();
});

app.UseRateLimiter();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Correlation-Id"] = context.TraceIdentifier;
    await next();
});

await using (var scope = app.Services.CreateAsyncScope())
{
    var metadataDb = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
    await metadataDb.Database.MigrateAsync();

    await BuiltInScheduledJobTemplates.SeedAsync(metadataDb);

    await BuiltInCrmTemplate.SeedAsync(metadataDb);

    await BuiltInPurchaseTemplate.SeedAsync(metadataDb);

    var runtimeDb = scope.ServiceProvider.GetRequiredService<TenantRuntimeDbContext>();

    await runtimeDb.Database.MigrateAsync();

    //if (app.Environment.IsDevelopment())
    //    await DevelopmentSeed.SeedAsync(metadataDb);
}

// app.UseTickerQ();

app.MapScalarApiReference(o =>
{
    o.DarkMode = true;
    o.WithTitle("Sorte Design Studio API Docs");
    o.WithTitle("Sorte Design Studio API Documentation")
               .WithTheme(ScalarTheme.Purple)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };
});

if (app.Environment.IsDevelopment())
{
    // Aspire polls /health frequently. Keep that liveness probe independent of
    // dependency-check cancellation; use /ready for the registered health checks.
    app.MapGet("/health", () => Results.Ok()).AllowAnonymous();
    app.MapGet("/alive", () => Results.Ok()).AllowAnonymous();
    app.MapHealthChecks("/ready").AllowAnonymous();
}

var endpoint = Environment.GetEnvironmentVariable("OLLAMA_LLAMA3_URI");
var modelName = Environment.GetEnvironmentVariable("OLLAMA_LLAMA3_MODEL");

/*app.MapPost("/chat", async (Microsoft.Extensions.AI.IChatClient chatClient, string prompt) =>
{
    var response = await chatClient. (prompt);
    return Results.Ok(response.Message.Text);
});*/

var buildersApi = app.MapGroup("/api/v1")
                     .WithTags("Builders")
                     .RequireAuthorization()
                     .RequireRateLimiting("builders-api")
                     .AddEndpointFilter<TenantAccessEndpointFilter>();

app.MapEndpoints(buildersApi);
SorteFederation.Builders.Endpoints.Connectors.IntegrationWebhookEndpoints.Map(app);
PublishedApplicationAiEndpoints.Map(app.MapGroup("/api/v1").WithTags("Published application AI").RequireRateLimiting("builders-api"));
BuilderApplicationUserEndpoints.MapEndpoint(app.MapGroup("/api/v1").WithTags("Builders"));
BuilderWorkspaceEndpoints.Map(app.MapGroup("/api/v1").WithTags("Builders"));
TenantAccessEndpoints.Map(app.MapGroup("/api/v1").WithTags("Builders"));
SystemDashboardEndpoints.Map(app.MapGroup("/api/v1").WithTags("Builders"));

app.MapOpenApi().CacheOutput();

app.MapLogLevelHandler();

if (app.Environment.IsDevelopment())
    app.UseHangfireDashboard("/hangfire");

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

if (File.Exists(Path.Combine(spaRoot, "index.html")))
{
    // Static assets are served by the earlier UseStaticFiles middleware.
    // Use a fallback endpoint for Angular routes instead of SpaDefaultPageMiddleware,
    // which can fail when the packaged SPA file provider differs from the web root.
    app.MapFallbackToFile("index.html");
}
else
{
    app.Logger.LogInformation(
        "Builder SPA assets were not found at {SpaRoot}; serving API routes without SPA fallback.",
        spaRoot);
}

app.Run();

