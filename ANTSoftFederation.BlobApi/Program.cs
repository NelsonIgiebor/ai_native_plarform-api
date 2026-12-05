
global using SorteFederation.Logger;
using SorteFederation.BlobApi;
using System.Net.Sockets;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
 
builder.Host.UseSorteFederationLogging();

builder.AddApplicationServices();

var app = builder.Build();
 
var imageDirectory = Path.Combine(builder.Environment.ContentRootPath, "Images");
if (!Directory.Exists(imageDirectory))
    Directory.CreateDirectory(imageDirectory);

var videosDirectory = Path.Combine(builder.Environment.ContentRootPath, "Videos");
if (!Directory.Exists(videosDirectory))
    Directory.CreateDirectory(videosDirectory);

var docsDirectory = Path.Combine(builder.Environment.ContentRootPath, "Documents");
if (!Directory.Exists(docsDirectory))
    Directory.CreateDirectory(docsDirectory);

var applicationDocsDirectory = Path.Combine(builder.Environment.ContentRootPath, "AppDocs");
if (!Directory.Exists(applicationDocsDirectory))
    Directory.CreateDirectory(applicationDocsDirectory);

var imageDirectoryProvider = new PhysicalFileProvider(imageDirectory);
var videoDirectoryProvider = new PhysicalFileProvider(videosDirectory);

var photoGalleryDirectoryProvider = new PhysicalFileProvider(videosDirectory);

if (!Directory.Exists(photoGalleryDirectoryProvider.Root))
    Directory.CreateDirectory(photoGalleryDirectoryProvider.Root);

var figgleText = FiggleFonts.Doom.Render(builder.Configuration.GetSection("app:name").Value); 
app.MapGet("/", ctx => ctx.Response.WriteAsync(figgleText)); 

ApiVersionSet apiVersionSet = app.NewApiVersionSet()
                                 .HasApiVersion(new ApiVersion(1))
                                 .ReportApiVersions()
                                 .Build();

RouteGroupBuilder versionedGrp = app.MapGroup("api/v{version:apiVersion}")
                                    .WithApiVersionSet(apiVersionSet)
                                    ;

app.MapBlobApi();

app.MapOpenApi().CacheOutput();

app.MapScalarApiReference(o =>
{
    o.DarkMode = true;

    //o.WithTitle($"{builder.Configuration.GetSection("app:name").Value} Documentations").WithSidebar(true);

    o.Authentication = new ScalarAuthenticationOptions
    {

    };

});

app.UseRouting();

app.UseCors("UppaPlatformPolicy");
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();

app.UseHttpsRedirection();

app.MapLogLevelHandler();

await using (var scope = app.Services.CreateAsyncScope())
{
    var blobDb = scope.ServiceProvider.GetRequiredService<BlobDbContext>();
    var databaseConnection = blobDb.Database.GetDbConnection();
    app.Logger.LogInformation("Applying Blob API migrations to PostgreSQL database {Database} on {DataSource}.",
        databaseConnection.Database, databaseConnection.DataSource);
    // Initial migrations may perform schema creation and index builds. Give PostgreSQL
    // enough time to answer those commands before treating a slow startup as a failure.
    blobDb.Database.SetCommandTimeout(TimeSpan.FromMinutes(3));
    const int maxAttempts = 8;
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await blobDb.Database.MigrateAsync();
            break;
        }
        catch (Exception exception) when (attempt < maxAttempts && IsTransientDatabaseStartupError(exception))
        {
            var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt)));
            app.Logger.LogWarning(exception,
                "Blob database migration attempt {Attempt}/{MaxAttempts} failed transiently. Retrying in {DelaySeconds} seconds.",
                attempt, maxAttempts, delay.TotalSeconds);
            await Task.Delay(delay, app.Lifetime.ApplicationStopping);
        }
    }
}

app.Run();

static bool IsTransientDatabaseStartupError(Exception exception)
{
    for (Exception? current = exception; current is not null; current = current.InnerException)
        if (current is TimeoutException or IOException or SocketException)
            return true;

    if (exception is Npgsql.PostgresException postgresException)
        return postgresException.SqlState.StartsWith("08", StringComparison.Ordinal) ||
               postgresException.SqlState == "57P03";

    return exception is Npgsql.NpgsqlException;
}
