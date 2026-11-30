
using SorteFederation.Identity.Api.Bootstraping;
using SorteFederation.Logger;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddProblemDetails();

//builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16_384);

builder.AddApplicationServices();

builder.Host.UseSorteFederationLogging();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages(async context => await Results.Problem(statusCode: context.HttpContext.Response.StatusCode).ExecuteAsync(context.HttpContext));
app.UseApiDocumentationAccess();

// Use an explicit trusted public origin; never trust client-supplied forwarded host headers.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/v1/auth/external") && Uri.TryCreate(app.Configuration["Identity:PublicOrigin"], UriKind.Absolute, out var origin) && origin.Scheme == "https")
    { context.Request.Scheme = "https"; context.Request.Host = new HostString(origin.Authority); }
    await next(context);
});

app.UseAuthentication();
app.UseRequestTimeouts();
app.UseAuthorization();
app.UseRateLimiter();

if (app.DocumentationEnabled()) app.MapOpenApi("/api/{documentName}/openapi.json").AsPublicContract();

app.MapEndpointModules();
app.MapSocialAuthentication();
app.MapDefaultEndpoints();

await app.Services.GetRequiredService<TokenIssuer>().InitializeAsync();

app.Run();

public partial class IdentityProgram;



