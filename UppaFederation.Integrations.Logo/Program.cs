using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;
using UppaFederation.Integrations.Logo.Endpoints;
using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Services;
using UppaFederation.Integrations.Logo.Services.Purchasing;

// Uppa Logo adapter (formerly MaliAdaptör / LogoB2B adapter). Installed in the customer's network next to Logo:
// reads Logo with SQL, writes through Logo REST, and serves Uppa's IntegrationsApi over HTTP (X-Api-Key).
var builder = WebApplication.CreateBuilder(args);

// Secrets stay out of appsettings*.json: a git-ignored secrets.json next to the executable, then environment
// variables (Logo__ApiPassword, Security__ApiKey, ...), then the command line.
builder.Configuration.AddJsonFile("secrets.json", optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

if ((builder.Configuration["Builder:IntegrationSyncApiKey"]?.Length ?? 0) < 16)
    throw new InvalidOperationException("Builder:IntegrationSyncApiKey must be a secret of at least 16 characters; it protects both the Builder sync endpoint and local SQLite credentials.");

// Every /api call needs X-Api-Key; refuse to start without a usable key rather than fail on each request.
if ((builder.Configuration["Security:ApiKey"]?.Trim().Length ?? 0) < 16)
    throw new InvalidOperationException("Security:ApiKey must be set (at least 16 characters), e.g. as environment variable Security__ApiKey.");

builder.AddServiceDefaults();
builder.Services.AddOpenApi();
// Field names exactly as declared (IsSuccessful, DataList, INTERNAL_REFERENCE, ...): Uppa's adapter definition uses them verbatim.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = null);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<LogoSettingsStore>();

builder.Services.AddOptions<LogoOptions>()
    .Bind(builder.Configuration.GetSection(LogoOptions.SectionName))
    .Validate(o => o.Firms.All(f => f.Number is >= 1 and <= 999 && f.PeriodNumber is >= 1 and <= 99),
        "Every Logo:Firms entry needs Number (1-999) and PeriodNumber (1-99). ");

builder.Services.AddHttpClient(ConfigLogoSettingProvider.HttpClientName)
    .ConfigurePrimaryHttpMessageHandler(sp =>
    {
        var handler = new HttpClientHandler();
        if (sp.GetRequiredService<IOptions<LogoOptions>>().Value.SkipCertificateValidation)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        return handler;
    });
builder.Services.AddSingleton<ILogoSettingProvider, ConfigLogoSettingProvider>();

// Sales side (contract 1.0)
builder.Services.AddScoped<CustomerLogoService>();
builder.Services.AddScoped<ProductLogoService>();
builder.Services.AddScoped<OrderLogoService>();
builder.Services.AddScoped<PaymentLogoService>();
builder.Services.AddScoped<ShippingAddressLogoService>();
builder.Services.AddScoped<BrandLogoService>();
builder.Services.AddScoped<CurrencyLogoService>();
builder.Services.AddScoped<PriceCardLogoService>();
// Purchase side (contract 1.1)
builder.Services.AddScoped<OrganizationLogoService>();
builder.Services.AddScoped<MasterDataLogoService>();
builder.Services.AddScoped<PurchaseOrderLogoService>();
builder.Services.AddScoped<PurchaseInvoiceLogoService>();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, _) =>
    {
        document.Info = new()
        {
            Title = "Logo Api Documentations",
            Version = "v1",
            Description = """
                Modern API for managing Logo API.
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

await app.Services.GetRequiredService<LogoSettingsStore>().InitializeAndImportIfEmptyAsync(app.Lifetime.ApplicationStopping);

app.UseExceptionHandler();

// Liveness only (no Logo call, no details), mapped in every environment: Uppa's connection test calls /health without a key.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });

if (app.Environment.IsDevelopment())
{ 
}

var api = app.MapGroup("/api").AddEndpointFilter<ApiKeyFilter>();
api.MapCustomerEndpoints();
api.MapProductEndpoints();
api.MapOrderEndpoints();
api.MapPaymentEndpoints();
api.MapShippingAddressEndpoints();
api.MapLookupEndpoints();
api.MapPurchasingEndpoints();

app.MapOpenApi();

app.MapScalarApiReference(o =>
{
    o.DarkMode = true;
    o.WithTitle("Logo API Documentation")
               .WithTheme(ScalarTheme.Purple)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };
});

app.Run();
