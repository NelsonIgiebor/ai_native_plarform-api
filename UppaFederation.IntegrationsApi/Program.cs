
using UppaFederation.Integrations.Contracts;
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();

var jwtKey = builder.Configuration["Auth:Jwt:Key"];

if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Auth:Jwt:Key must be configured with at least 32 bytes.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = builder.Configuration["Auth:Jwt:Issuer"] ?? "uppa.portal",
        ValidateAudience = true,
        ValidAudience = builder.Configuration["Auth:Jwt:Audience"] ?? "uppa",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        RoleClaimType = ClaimTypes.Role
    };

}).AddJwtBearer("BuilderAppUser", options =>
{
    var builderUsers = builder.Configuration.GetSection("Auth:BuilderUsers");
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = builderUsers["Issuer"] ?? "sorte.builder.users",
        ValidateAudience = true,
        ValidAudience = builderUsers["Audience"] ?? "sorte.builder.apps",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = ClaimTypes.NameIdentifier
    };
});

builder.Services.AddAuthorization(options => options.DefaultPolicy = new AuthorizationPolicyBuilder(
    JwtBearerDefaults.AuthenticationScheme, "BuilderAppUser").RequireAuthenticatedUser().Build());

builder.Services.AddHttpContextAccessor();
builder.Services.AddServiceDiscovery();

builder.Services.AddSingleton<UppaFederation.Connectors.Json.IDataAdapter, JsonDataAdapter>();
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("logo.unity", "logo_unity"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("logo.sqlserver", "sqlserver"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("api.rest", "rest"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("sap.business-one", "rest"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("netsis.rest", "rest"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("canias.wsr", "rest"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("workcube.wex", "rest"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("database.postgresql", "postgresql"));
builder.Services.AddSingleton<IErpConnectorProvider>(_ => new ErpConnectorProvider("database.sqlserver", "sqlserver"));
builder.Services.AddSingleton<ErpConnectorProviderRegistry>();
builder.Services.AddSingleton<ConfiguredConnectors>();
builder.Services.AddSingleton<LogoUnityConnector>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<CanonicalModelCatalogProxy>();

builder.Services.AddHttpClient("logo-native", c => c.Timeout = TimeSpan.FromSeconds(4)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

builder.Services.AddHttpClient("configured-connectors", c => c.Timeout = TimeSpan.FromSeconds(4)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient("builder-tenant-integrations", c =>
{
    c.BaseAddress = new Uri("http://portal-builder/");
    c.Timeout = TimeSpan.FromSeconds(4);
}).AddServiceDiscovery().ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, _) =>
    {
        document.Info = new()
        {
            Title = "Uppa Integrations Documentations",
            Version = "v1",
            Description = """
                Modern API for managing Integrations API.
                Supports JSON and XML responses.
                Rate limited to 1000 requests per hour.
                """,
            Contact = new()
            {
                Name = "API Support"
            }
        };
        return Task.CompletedTask;
    });
});

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();

app.MapConfiguredConnectors();

app.MapGet("/api/v1/canonical-models", async (CanonicalModelCatalogProxy catalogProxy, CancellationToken token) =>
{
    try { return Results.Ok(await catalogProxy.GetActiveAsync(token)); }
    catch (UnauthorizedAccessException) { return Results.Unauthorized(); }
    catch (HttpRequestException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
}).RequireAuthorization().WithTags("Canonical ERP models");

app.MapPost("/api/v1/integrations/canonical-map/preview", async (CanonicalMapRequestV1 request,
    CanonicalModelCatalogProxy catalogProxy, CancellationToken token) =>
{
    try
    {
        if (request.Mappings is null || request.Mappings.Length is < 1 or > 64)
            return Results.BadRequest("Provide between 1 and 64 canonical field mappings.");
        var catalog = await catalogProxy.GetActiveAsync(token);
        return Results.Ok(CanonicalRecordMapperV1.Preview(catalog, request.EntityKey, request.Source, request.Mappings));
    }
    catch (ArgumentException error)
    {
        return Results.Problem(statusCode: 422, title: "Invalid canonical mapping.", detail: error.Message);
    }
    catch (UnauthorizedAccessException) { return Results.Unauthorized(); }
    catch (HttpRequestException) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
}).RequireAuthorization().WithTags("Canonical ERP models");

app.MapGet("/api/v1/connectors", (UppaFederation.Connectors.Json.IDataAdapter adapter) => Results.Ok(new[] { adapter.Describe() }))
    .WithTags("Connectors");

app.MapPost("/api/v1/integrations/json/map", (MapRequestV1 request, UppaFederation.Connectors.Json.IDataAdapter adapter, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(adapter.Map(request, ct));
    }
    catch (AdapterValidationException error)
    {
        return Results.Problem(statusCode: 422, title: "Invalid mapping.", detail: error.Message);
    }

})
.WithMetadata(new OperationBudget("integration-map", 120)).WithTags("Integrations");

var figgleText = FiggleFonts.Standard.Render(builder.Configuration.GetSection("app:name").Value ?? "Sorte-Gateway");
app.MapGet("/", ctx => ctx.Response.WriteAsync(figgleText));

app.MapOpenApi();

app.MapScalarApiReference(o =>
{
    o.DarkMode = true;
    o.WithTitle("Uppa Integraion API Documentation")
               .WithTheme(ScalarTheme.Purple)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };
});
app.Run();

public partial class IntegrationsApiProgram;
