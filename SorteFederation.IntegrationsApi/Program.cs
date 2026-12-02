
using Figgle.Fonts;
using Scalar.AspNetCore;
using SorteFederation.ApiDefaults;
using SorteFederation.Connectors.Json;
using SorteFederation.Execution.Contracts;
using SorteFederation.IntegrationsApi;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();

//builder.Host.UseSorteFederationLogging();

builder.Services.AddSingleton<IDataAdapter, JsonDataAdapter>();

builder.Services.AddSingleton<ConfiguredConnectors>();

builder.Services.AddSingleton<LogoUnityConnector>();

builder.Services.AddHttpClient("logo-native", c => c.Timeout = TimeSpan.FromSeconds(4)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

builder.Services.AddHttpClient("configured-connectors", c => c.Timeout = TimeSpan.FromSeconds(4)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, _) =>
    {
        document.Info = new()
        {
            Title = "Sorte Integrations Documentations",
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

app.MapConfiguredConnectors();

app.MapGet("/api/v1/connectors", (IDataAdapter adapter) => Results.Ok(new[] { adapter.Describe() }))
    .WithTags("Connectors");

app.MapPost("/api/v1/integrations/json/map", (MapRequestV1 request, IDataAdapter adapter, CancellationToken ct) =>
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
    o.WithTitle("Sorte PAyment API Documentation")
               .WithTheme(ScalarTheme.Purple)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };
});
app.Run();

public partial class IntegrationsApiProgram;
