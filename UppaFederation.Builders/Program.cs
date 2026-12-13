
using UppaFederation.Builders;
using Hangfire.PostgreSql;
using ModelContextProtocol.AspNetCore;
using UppaFederation.Builders.Services.Published;
using UppaFederation.Builders.Licensing;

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
builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<PublishedApplicationMcpTools>();

builder.Host.UseUppaFederationLogging();
builder.Services.AddHttpClient("builders-connectors", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddHostedService<DesignerStudioTemplateReleaseSubscriber>();
 
var spaRoot = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
if (!File.Exists(Path.Combine(spaRoot, "index.html")))
{
    var outputSpaRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    if (File.Exists(Path.Combine(outputSpaRoot, "index.html")))
        spaRoot = outputSpaRoot;
}

builder.WebHost.UseWebRoot(spaRoot);

var hangfireConnection = BuilderDatabaseConnectionString.Resolve(builder.Configuration);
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
    context.Response.Headers["X-Correlation-Id"] = context.TraceIdentifier;
    if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
    {
        app.Logger.LogInformation("Request was canceled by the client for {Path}. TraceId: {TraceId}",
            context.Request.Path, context.TraceIdentifier);
        context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
        return;
    }
    if (exception is not null)
        app.Logger.LogError(exception, "Unhandled request failure for {Path}. TraceId: {TraceId}", context.Request.Path, context.TraceIdentifier);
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
    var requestPath = context.Request.Path.Value;
    if (string.Equals(requestPath, "/config/pwa/manifest.json", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(requestPath, "/service-worker.js", StringComparison.OrdinalIgnoreCase))
    {
        if (!Guid.TryParse(context.Request.Query["tenantId"], out var tenantId) ||
            !Guid.TryParse(context.Request.Query["applicationId"], out var applicationId))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var db = context.RequestServices.GetRequiredService<BuilderDbContext>();
        var publishedApp = await db.Applications.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.Id == applicationId && item.TenantId == tenantId &&
                item.Status == DefinitionStatus.Published && item.RecordState == RecordState.Active)
            .Select(item => new { item.Id, item.TenantId, item.Name, item.PublishedVersion, item.Slugs })
            .SingleOrDefaultAsync(context.RequestAborted);

        var configuredBaseDomain = (builder.Configuration["Builder:Hosting:BaseDomain"] ?? "uppaplatform.com")
            .Trim().Trim('.').ToLowerInvariant();

        var requestHost = (context.Request.Headers["X-Uppa-Published-Host"].FirstOrDefault() ?? context.Request.Host.Host)
            .Trim().TrimEnd('.').ToLowerInvariant();

        var belongsToHost = publishedApp?.Slugs?.Any(slug =>
            string.Equals(requestHost, $"{slug}.{configuredBaseDomain}", StringComparison.OrdinalIgnoreCase)) == true;

        if (publishedApp is null || !belongsToHost)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var screens = await db.ApplicationScreens.IgnoreQueryFilters().AsNoTracking()
            .Where(screen => screen.TenantId == tenantId && screen.ApplicationId == applicationId &&
                screen.RecordState == RecordState.Active)
            .Select(screen => new { screen.Key, screen.CreatedAt })
            .ToListAsync(context.RequestAborted);

        var menus = await db.ApplicationMenuItems.IgnoreQueryFilters().AsNoTracking()
            .Where(menu => menu.TenantId == tenantId && menu.ApplicationId == applicationId &&
                menu.Visible && menu.RecordState == RecordState.Active)
            .OrderBy(menu => menu.SortOrder).ThenBy(menu => menu.Key)
            .Select(menu => new { menu.Key, menu.Route, menu.SortOrder })
            .ToListAsync(context.RequestAborted);

        var screenKeys = screens.Select(screen => screen.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var startScreen = menus
            .Where(menu => menu.Route == $"/builder/applications/{applicationId}/screens/{menu.Key}" && screenKeys.Contains(menu.Key))
            .OrderByDescending(menu => menu.Key.Equals("dashboard", StringComparison.OrdinalIgnoreCase))
            .ThenBy(menu => menu.SortOrder).ThenBy(menu => menu.Key)
            .Select(menu => menu.Key).FirstOrDefault()
            ?? screens.OrderBy(screen => screen.Key.Equals("dashboard", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(screen => screen.CreatedAt).Select(screen => screen.Key).FirstOrDefault();

        if (string.IsNullOrWhiteSpace(startScreen))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var startUrl = $"/app/{tenantId}/{applicationId}/{Uri.EscapeDataString(startScreen)}";
        var version = Uri.EscapeDataString(publishedApp.PublishedVersion ?? "0");
        if (string.Equals(requestPath, "/config/pwa/manifest.json", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                id = $"/app/{tenantId}/{applicationId}/",
                name = publishedApp.Name,
                short_name = publishedApp.Name.Length > 16 ? publishedApp.Name[..16] : publishedApp.Name,
                start_url = startUrl,
                scope = "/",
                display = "standalone",
                background_color = "#f4f5fa",
                theme_color = "#4f3b8f",
                icons = new[]
                {
                    new { src = "/pwa-app-icon.svg", sizes = "any", type = "image/svg+xml", purpose = "any" }
                }
            }, cancellationToken: context.RequestAborted);
            return;
        }

        var worker = """
            const params = new URL(self.location.href).searchParams;
            const tenant = params.get('tenantId');
            const app = params.get('applicationId');
            const version = params.get('v') || '0';
            const cacheName = `uppa-shell-${tenant}-${app}-${version}`;
            const cachePrefix = `uppa-shell-${tenant}-${app}-`;
            self.addEventListener('install', event => {
              event.waitUntil(caches.open(cacheName).then(cache => cache.add('/')).then(() => self.skipWaiting()));
            });
            self.addEventListener('activate', event => {
              event.waitUntil(caches.keys().then(keys => Promise.all(keys
                .filter(key => key.startsWith(cachePrefix) && key !== cacheName)
                .map(key => caches.delete(key)))).then(() => self.clients.claim()));
            });
            self.addEventListener('fetch', event => {
              const request = event.request;
              const url = new URL(request.url);
              if (request.method !== 'GET' || url.origin !== self.location.origin ||
                  url.pathname.startsWith('/api/') || url.pathname.startsWith('/auth/')) return;
              if (url.pathname === '/config/gateway.json') {
                event.respondWith(fetch(request).then(response => {
                  if (response.ok) {
                    const copy = response.clone();
                    void caches.open(cacheName).then(cache => cache.put(request, copy));
                  }
                  return response;
                }).catch(async () => (await caches.match(request)) || Response.error()));
                return;
              }
              if (request.mode === 'navigate') {
                event.respondWith(fetch(request).catch(async () => (await caches.match('/')) || Response.error()));
                return;
              }
              if (url.pathname.startsWith('/app/')) return;
              const isStaticBundle = /^\/(?:main|chunk|polyfills|styles)-[^/]+\.(?:js|css)$/.test(url.pathname);
              const isPlatformFont = /^\/fonts\/[^/]+\.(?:woff2?|ttf)$/.test(url.pathname);
              if (!isStaticBundle && !isPlatformFont && url.pathname !== '/pwa-app-icon.svg') return;
              event.respondWith(caches.match(request).then(cached => cached || fetch(request).then(response => {
                if (response.ok && response.type === 'basic' && !/no-store|private/i.test(response.headers.get('cache-control') || '')) {
                  const copy = response.clone();
                  void caches.open(cacheName).then(cache => cache.put(request, copy));
                }
                return response;
              })));
            });
            """;
        context.Response.ContentType = "application/javascript; charset=utf-8";
        context.Response.Headers["Service-Worker-Allowed"] = "/";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(worker, context.RequestAborted);
        return;
    }

    if (context.Request.Path.Value?.Equals("/config/gateway.json", StringComparison.OrdinalIgnoreCase) == true)
    {
        object? publishedApplication = null;
        var baseDomain = (builder.Configuration["Builder:Hosting:BaseDomain"] ?? "uppaplatform.com")
            .Trim().Trim('.').ToLowerInvariant();

        var publishedHost = context.Request.Headers["X-Uppa-Published-Host"].FirstOrDefault()?.Trim().TrimEnd('.').ToLowerInvariant();

        var validBaseDomain = Regex.IsMatch(baseDomain,
            @"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z");

        if (validBaseDomain && !string.IsNullOrWhiteSpace(publishedHost) &&
            publishedHost.EndsWith("." + baseDomain, StringComparison.Ordinal) &&
            publishedHost[..^(baseDomain.Length + 1)].Length is > 0 and <= 63 &&
            !publishedHost[..^(baseDomain.Length + 1)].Contains('.') &&
            Regex.IsMatch(publishedHost[..^(baseDomain.Length + 1)],
                @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z"))
        {
            var slug = publishedHost[..^(baseDomain.Length + 1)];
            var db = context.RequestServices.GetRequiredService<BuilderDbContext>();
            var candidateApps = await db.Applications.IgnoreQueryFilters().AsNoTracking()
                .Where(app => app.Status == DefinitionStatus.Published && app.RecordState == RecordState.Active && app.Slugs != null)
                .Select(app => new { app.Id, app.TenantId, app.Slugs, app.PublishedVersion })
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
                    .OrderByDescending(menu => menu.Key.ToLower() == "dashboard")
                    .ThenBy(menu => menu.SortOrder).ThenBy(menu => menu.Key)
                    .Select(menu => menu.Key).FirstOrDefault()
                    ?? screens.OrderBy(screen => screen.Key.ToLower() == "dashboard" ? 0 : 1)
                        .ThenBy(screen => screen.CreatedAt).Select(screen => screen.Key).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(startScreenKey))
                    publishedApplication = new { tenantId = publishedApp.TenantId, applicationId = publishedApp.Id, startScreenKey, publishedApp.PublishedVersion };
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
app.UseCors("uppaPolicy");

app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<BuilderLicenseMiddleware>();

app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        Guid.TryParse(context.Request.RouteValues["applicationId"]?.ToString(), out var applicationId) &&
        !(HttpMethods.IsGet(context.Request.Method) && context.Request.Path.Value!.EndsWith("/published", StringComparison.OrdinalIgnoreCase)))
    {
        var isReadOnlyPublishedAgentQuery = HttpMethods.IsPost(context.Request.Method) &&
            context.Request.Path.Value?.EndsWith("/published-runtime/assistant/" + applicationId + "/agent-query", StringComparison.OrdinalIgnoreCase) == true;
        var db = context.RequestServices.GetRequiredService<BuilderDbContext>();
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId, context.RequestAborted);

        if (application is null) { context.Response.StatusCode = 404; return; }

        if (await db.ApplicationDeletionRequests.AsNoTracking()
                    .AnyAsync(x => x.ApplicationId == applicationId && x.Status == ApplicationDeletionRequestStatus.Pending, context.RequestAborted))
        {
            context.Response.StatusCode = 423;
            await context.Response.WriteAsync("This application is locked while its deletion request is pending approval.", context.RequestAborted);
            return;
        }
        var allowed = isReadOnlyPublishedAgentQuery
            ? true // The endpoint's published-runtime service performs tenant, publication, and row/field checks.
            : HttpMethods.IsGet(context.Request.Method)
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

app.MapScalarApiReference(o =>
{
    o.DarkMode = true;
    o.WithTitle("uppa Design Studio API Docs");
    o.WithTitle("uppa Design Studio API Documentation")
               .WithTheme(ScalarTheme.Purple)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };
});

if (app.Environment.IsDevelopment())
{ 
    app.MapGet("/health", () => Results.Ok()).AllowAnonymous();
    app.MapGet("/alive", () => Results.Ok()).AllowAnonymous();
    app.MapHealthChecks("/ready").AllowAnonymous();
}

var endpoint = Environment.GetEnvironmentVariable("OLLAMA_LLAMA3_URI");
var modelName = Environment.GetEnvironmentVariable("OLLAMA_LLAMA3_MODEL");
 
var buildersApi = app.MapGroup("/api/v1")
                     .WithTags("Builders")
                     .RequireAuthorization()
                     .RequireRateLimiting("builders-api")
                     .AddEndpointFilter<TenantAccessEndpointFilter>();

app.MapEndpoints(buildersApi);
BuilderLicenseEndpoints.Map(app);
LogoSettingsSyncEndpoints.Map(app);
UppaFederation.Builders.Endpoints.Connectors.IntegrationWebhookEndpoints.Map(app);

PublishedApplicationAiEndpoints.Map(app.MapGroup("/api/v1").WithTags("Published application AI").RequireRateLimiting("builders-api"));

app.MapMcp("/api/v1/published-runtime/mcp")
    .RequireAuthorization(PublishedApplicationAiEndpoints.RuntimeUserPolicy)
    .RequireRateLimiting("builders-api");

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
    app.MapFallbackToFile("index.html");
}
else
{
    app.Logger.LogInformation(
        "Builder SPA assets were not found at {SpaRoot}; serving API routes without SPA fallback.",
        spaRoot);
}

app.Run();

