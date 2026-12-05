using Microsoft.Extensions.Configuration;
using Npgsql;

namespace SorteFederation.Builders.Data;

/// <summary>Resolves and validates the shared Builder database connection consistently.</summary>
public static class BuilderDatabaseConnectionString
{
    private static readonly string[] ConfigurationNames =
    [
        "SortePlatformBuilderDb2027",
        "UppaPlatformBuilderDb2027",
        "builders-db",
        "UppaPortalDb",
        "ANTPortalDb",
        "DefaultConnection"
    ];

    public static string Resolve(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        foreach (var name in ConfigurationNames)
        {
            var connectionString = configuration.GetConnectionString(name);
            if (string.IsNullOrWhiteSpace(connectionString))
                continue;

            try
            {
                var parsed = new NpgsqlConnectionStringBuilder(connectionString);
                if (string.IsNullOrWhiteSpace(parsed.Host))
                    throw new InvalidOperationException(
                        $"The configured Builder PostgreSQL connection string '{name}' has no Host. " +
                        "Check the Aspire connection-string reference and its environment-variable name.");
            }
            catch (ArgumentException exception)
            {
                throw new InvalidOperationException(
                    $"The configured Builder PostgreSQL connection string '{name}' is invalid. " +
                    "Check the Aspire connection-string reference and its environment-variable name.", exception);
            }

            return connectionString;
        }

        throw new InvalidOperationException(
            "The Builder PostgreSQL connection is missing. Configure the Aspire connection string " +
            "'SortePlatformBuilderDb2027' (legacy aliases are also accepted).");
    }
}
