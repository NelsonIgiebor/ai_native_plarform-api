using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace UppaFederation.Integrations.Logo.Providers;

/// <summary>Encrypted, local cache of tenant Logo connection settings.</summary>
public sealed class LogoSettingsStore(IConfiguration configuration, IHttpContextAccessor httpContextAccessor, ILogger<LogoSettingsStore> logger)
{
    private readonly string databasePath = ResolveDatabasePath(configuration);
    private readonly byte[] key = SHA256.HashData(Encoding.UTF8.GetBytes(
        "UppaFederation.Integrations.Logo.SQLite.v1:" + (configuration["Builder:IntegrationSyncApiKey"] ?? "")));

    public string RequestScope => $"{httpContextAccessor.HttpContext?.Request.Headers["X-Uppa-Tenant-Id"]}:{httpContextAccessor.HttpContext?.Request.Headers["X-Uppa-Application-Id"]}";

    public async Task InitializeAndImportIfEmptyAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        await using var connection = await OpenAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE IF NOT EXISTS LogoSettings (TenantId TEXT NOT NULL, ApplicationId TEXT NOT NULL, Payload BLOB NOT NULL, UpdatedUtc TEXT NOT NULL, PRIMARY KEY (TenantId, ApplicationId));";
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = "SELECT COUNT(*) FROM LogoSettings;";
            var count = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
            if (count > 0) return;
        }

        var baseUrl = configuration["Builder:BaseUrl"]?.TrimEnd('/');
        var apiKey = configuration["Builder:IntegrationSyncApiKey"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out _) || string.IsNullOrWhiteSpace(apiKey))
        {
            logger.LogInformation("Builder Logo settings sync is not configured; the local settings database remains empty.");
            return;
        }

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/internal/integrations/logo-settings");
            request.Headers.Add("X-Logo-Settings-Sync-Key", apiKey);
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var rows = await response.Content.ReadFromJsonAsync<List<BuilderLogoIntegrationRecord>>(cancellationToken: cancellationToken) ?? [];
            var defaults = configuration.GetSection(LogoOptions.SectionName).Get<LogoOptions>() ?? new LogoOptions();
            var configurations = BuildConfigurations(rows, defaults);
            foreach (var (tenantId, applicationId, options) in configurations)
                await SaveAsync(connection, tenantId, applicationId, options, cancellationToken);
            logger.LogInformation("Imported {Count} tenant/application Logo settings from Builder into local SQLite.", configurations.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not import Logo settings from Builder. Requests carrying tenant identity will fail closed until tenant settings are available.");
        }
    }

    public LogoOptions GetCurrent(LogoOptions fallback)
    {
        var tenantHeader = httpContextAccessor.HttpContext?.Request.Headers["X-Uppa-Tenant-Id"].ToString();
        var appHeader = httpContextAccessor.HttpContext?.Request.Headers["X-Uppa-Application-Id"].ToString();
        if (string.IsNullOrWhiteSpace(tenantHeader)) return fallback;
        if (!Guid.TryParse(tenantHeader, out var tenantId) || tenantId == Guid.Empty)
            throw new InvalidOperationException("The tenant identifier supplied to the Logo adapter is invalid.");
        if (!File.Exists(databasePath))
            throw new InvalidOperationException("The Logo settings database has no configuration for the requested tenant.");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = Guid.TryParse(appHeader, out var applicationId) && applicationId != Guid.Empty
            ? "SELECT Payload FROM LogoSettings WHERE TenantId = $tenant AND ApplicationId = $app LIMIT 1;"
            : "SELECT Payload FROM LogoSettings WHERE TenantId = $tenant LIMIT 2;";
        command.Parameters.AddWithValue("$tenant", tenantId.ToString("D"));
        if (Guid.TryParse(appHeader, out applicationId) && applicationId != Guid.Empty)
            command.Parameters.AddWithValue("$app", applicationId.ToString("D"));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("No Logo integration is configured for the requested tenant/application.");
        var payload = (byte[])reader[0];
        if (reader.Read()) throw new InvalidOperationException("X-Uppa-Application-Id is required when this tenant has multiple Logo integrations.");
        return JsonSerializer.Deserialize<LogoOptions>(Decrypt(payload)) ?? fallback;
    }

    private async Task SaveAsync(SqliteConnection connection, Guid tenantId, Guid applicationId, LogoOptions options, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO LogoSettings (TenantId, ApplicationId, Payload, UpdatedUtc) VALUES ($tenant, $app, $payload, $updated);";
        command.Parameters.AddWithValue("$tenant", tenantId.ToString("D"));
        command.Parameters.AddWithValue("$app", applicationId.ToString("D"));
        command.Parameters.Add("$payload", SqliteType.Blob).Value = Encrypt(JsonSerializer.SerializeToUtf8Bytes(options));
        command.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(token);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        await connection.OpenAsync(token);
        return connection;
    }

    private byte[] Encrypt(byte[] plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);
        return [.. nonce, .. tag, .. ciphertext];
    }

    private byte[] Decrypt(byte[] encrypted)
    {
        if (encrypted.Length < 28) throw new CryptographicException("Stored Logo settings are invalid.");
        var plaintext = new byte[encrypted.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(encrypted.AsSpan(0, 12), encrypted.AsSpan(28), encrypted.AsSpan(12, 16), plaintext);
        return plaintext;
    }

    private static string ResolveDatabasePath(IConfiguration configuration)
    {
        var configured = configuration["LogoSettings:DatabasePath"];
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        var mountedDirectory = configuration["LOGO_SETTINGS_DATA_PATH"];
        if (!string.IsNullOrWhiteSpace(mountedDirectory)) return Path.Combine(Path.GetFullPath(mountedDirectory), "logo-settings.db");
        return Path.Combine(AppContext.BaseDirectory, "App_Data", "logo-settings.db");
    }

    private static List<(Guid TenantId, Guid ApplicationId, LogoOptions Options)> BuildConfigurations(List<BuilderLogoIntegrationRecord> records, LogoOptions defaults)
    {
        var groups = records.GroupBy(x => (x.TenantId, x.ApplicationId));
        var result = new List<(Guid, Guid, LogoOptions)>();
        foreach (var group in groups)
        {
            var options = JsonSerializer.Deserialize<LogoOptions>(JsonSerializer.SerializeToUtf8Bytes(defaults)) ?? new LogoOptions();
            foreach (var record in group)
            {
                using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(record.ConfigurationJson) ? "{}" : record.ConfigurationJson);
                var config = document.RootElement;
                if (record.IntegrationType == 1)
                {
                    var connectionString = record.ConnectionString;
                    if (!string.IsNullOrWhiteSpace(connectionString))
                    {
                        var sql = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
                        options.DbUrl = sql.DataSource;
                        options.DbName = sql.InitialCatalog;
                        options.DbUserName = sql.UserID;
                        options.DbPassword = sql.Password;
                        options.DbEncrypt = sql.Encrypt != Microsoft.Data.SqlClient.SqlConnectionEncryptOption.Optional;
                        options.DbTrustServerCertificate = sql.TrustServerCertificate;
                    }
                    options.DbUrl = Value(config, "DbUrl", "Server", "DataSource", "Host") ?? options.DbUrl;
                    if (!string.IsNullOrWhiteSpace(options.DbUrl) && record.Port is > 0 && !options.DbUrl.Contains(','))
                        options.DbUrl = $"{options.DbUrl},{record.Port}";
                    options.DbName = record.DatabaseName ?? Value(config, "DbName", "Database", "InitialCatalog") ?? options.DbName;
                    options.DbUserName = record.UserName ?? Value(config, "DbUserName", "Username", "User") ?? options.DbUserName;
                    options.DbPassword = record.Password ?? options.DbPassword;
                    options.DbEncrypt = record.EnableSsl ?? Bool(config, "DbEncrypt", "Encrypt") ?? options.DbEncrypt;
                    options.DbTrustServerCertificate = Bool(config, "DbTrustServerCertificate", "TrustServerCertificate") ?? options.DbTrustServerCertificate;
                }
                else
                {
                    options.ApiUrl = Value(config, "ApiUrl", "BaseUrl", "Url") ?? options.ApiUrl;
                    if (!string.IsNullOrWhiteSpace(options.ApiUrl))
                    {
                        if (!Uri.TryCreate(options.ApiUrl, UriKind.Absolute, out var apiUri))
                        {
                            var scheme = record.EnableSsl == true ? "https://" : "http://";
                            Uri.TryCreate(scheme + options.ApiUrl.TrimStart('/'), UriKind.Absolute, out apiUri);
                        }
                        if (apiUri is not null)
                        {
                            if (record.Port is > 0 && apiUri.IsDefaultPort)
                                apiUri = new UriBuilder(apiUri) { Port = record.Port.Value }.Uri;
                            options.ApiUrl = apiUri.ToString().TrimEnd('/');
                        }
                    }
                    options.ApiUserName = record.UserName ?? Value(config, "ApiUserName", "Username", "User") ?? options.ApiUserName;
                    options.ApiPassword = record.Password ?? options.ApiPassword;
                    options.ClientBasicAuth = record.Token ?? options.ClientBasicAuth;
                    options.SkipCertificateValidation = Bool(config, "SkipCertificateValidation", "AllowInvalidCertificate") ?? false;
                }
                options.FirmNumber = Int(config, "FirmNumber", "FirmNo") ?? options.FirmNumber;
                options.PeriodNumber = Int(config, "PeriodNumber", "PeriodNo") ?? options.PeriodNumber;
                options.WareHouseNumber = Value(config, "WareHouseNumber", "WarehouseNumber") ?? options.WareHouseNumber;
                options.DbCommandTimeoutSeconds = Int(config, "DbCommandTimeoutSeconds") ?? options.DbCommandTimeoutSeconds;
            }
            if (options.DbUrl.Length > 0 && options.DbName.Length > 0 && options.FirmNumber is >= 1 and <= 999 && options.PeriodNumber is >= 1 and <= 99)
                result.Add((group.Key.TenantId, group.Key.ApplicationId, options));
        }
        return result;
    }

    private static string? Value(JsonElement config, params string[] names)
    {
        foreach (var property in config.EnumerateObject())
            if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(property.Value.GetString())) return property.Value.GetString();
        return null;
    }

    private static int? Int(JsonElement config, params string[] names)
    {
        foreach (var property in config.EnumerateObject())
            if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase) && property.Value.TryGetInt32(out var number)) return number;
        return null;
    }

    private static bool? Bool(JsonElement config, params string[] names)
    {
        foreach (var property in config.EnumerateObject())
            if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase) && (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)) return property.Value.GetBoolean();
        return null;
    }

    private sealed record BuilderLogoIntegrationRecord(Guid TenantId, Guid ApplicationId, int IntegrationType, string ProviderKey,
        string ConfigurationJson, int? Port, string? UserName, string? Password, string? Token, string? ConnectionString,
        string? DatabaseName, bool? EnableSsl);
}
