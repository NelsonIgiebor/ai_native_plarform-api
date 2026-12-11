using UppaFederation.Builders.Data.Domain;

namespace UppaFederation.Builders.Endpoints;

/// <summary>Private service-to-service endpoint used to seed the Logo adapter's local settings store.</summary>
public static class LogoSettingsSyncEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/v1/internal/integrations/logo-settings", async (HttpContext http, BuilderDbContext db,
            IConfiguration configuration, CancellationToken token) =>
        {
            var expected = configuration["Integrations:LogoSettingsSyncApiKey"];
            var supplied = http.Request.Headers["X-Logo-Settings-Sync-Key"].ToString();
            if (!SecretEquals(expected, supplied)) return Results.Unauthorized();

            http.Response.Headers.CacheControl = "no-store, private";
            http.Response.Headers.Pragma = "no-cache";
            var records = await db.TenantIntegrationConfigurations.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.RecordState == RecordState.Active &&
                    (EF.Functions.ILike(x.ProviderKey, "%logo%") || EF.Functions.ILike(x.Name, "%logo%")) &&
                    (x.IntegrationType == IntegrationType.Api || x.IntegrationType == IntegrationType.DbServer))
                .Select(x => new LogoSettingsSyncRecord(x.TenantId, x.ApplicationId, x.IntegrationType, x.ProviderKey,
                    x.ConfigurationJson, x.Port, x.UserName, x.Password, x.Token, x.ConnectionString, x.DatabaseName, x.EnableSsl))
                .Take(500)
                .ToListAsync(token);
            return Results.Ok(records);
        }).AllowAnonymous().WithTags("Internal integration sync");
    }

    private static bool SecretEquals(string? expected, string supplied)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(supplied)) return false;
        var expectedHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(expected));
        var suppliedHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(supplied));
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expectedHash, suppliedHash);
    }
}

public sealed record LogoSettingsSyncRecord(Guid TenantId, Guid ApplicationId, IntegrationType IntegrationType, string ProviderKey,
    string ConfigurationJson, int? Port, string? UserName, string? Password, string? Token, string? ConnectionString,
    string? DatabaseName, bool? EnableSsl);
