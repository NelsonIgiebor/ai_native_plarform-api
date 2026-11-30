
namespace SorteFederation.Identity.Api.Persistence;

public static class IdentityDatabaseMigrator
{
    public const string RuntimeRole = "sorte_identity_runtime";

    public static async Task MigrateAsync(string adminConnection, string runtimePassword, CancellationToken ct = default)
    {
        if (runtimePassword.Length < 24) throw new InvalidOperationException("Use a generated runtime database password of at least 24 characters.");
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var role = new NpgsqlCommand("""
            SELECT pg_advisory_xact_lock(91724001);
            DO $$ BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'sorte_identity_runtime') THEN
                    CREATE ROLE sorte_identity_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
                END IF;
            END $$;
            """, connection, transaction)) await role.ExecuteNonQueryAsync(ct);
        // Use PostgreSQL quoting for the password; never interpolate or log a secret.
        await using var format = new NpgsqlCommand("SELECT format('ALTER ROLE sorte_identity_runtime NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L', @password)", connection, transaction);
        format.Parameters.AddWithValue("password", runtimePassword);
        var passwordSql = (string)(await format.ExecuteScalarAsync(ct))!;
        await using (var password = new NpgsqlCommand(passwordSql, connection, transaction)) await password.ExecuteNonQueryAsync(ct);
        await using (var history = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS identity; CREATE TABLE IF NOT EXISTS identity.schema_versions(version integer PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())", connection, transaction)) await history.ExecuteNonQueryAsync(ct);
        foreach (var (version, resource) in new[] { (1, "001_initial.sql"), (2, "002_integration_credentials.sql"), (3, "003_execution_permissions.sql"), (4, "004_metadata_permissions.sql"), (5, "005_notification_permissions.sql"), (6, "006_payment_permissions.sql"), (7, "007_application_permissions.sql"), (8, "008_payment_lifecycle_permissions.sql"), (9, "009_subscription_permissions.sql"), (10, "010_external_logins.sql"), (11, "011_mobile_login.sql"), (12, "012_account_kinds.sql") })
        {
            await using var applied = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM identity.schema_versions WHERE version = @version)", connection, transaction);
            applied.Parameters.AddWithValue("version", version);
            if ((bool)(await applied.ExecuteScalarAsync(ct))!) continue;
            using var stream = typeof(IdentityDatabaseMigrator).Assembly.GetManifestResourceStream($"sortePlatform.Identity.Core.Persistence.{resource}")!;
            using var reader = new StreamReader(stream);
            await using (var schema = new NpgsqlCommand(await reader.ReadToEndAsync(ct), connection, transaction)) await schema.ExecuteNonQueryAsync(ct);
            await using var record = new NpgsqlCommand("INSERT INTO identity.schema_versions(version) VALUES (@version)", connection, transaction);
            record.Parameters.AddWithValue("version", version);
            await record.ExecuteNonQueryAsync(ct);
        }
        await MessagingDatabase.EnsureOutboxAsync(connection,transaction,RuntimeRole,ct);
        await transaction.CommitAsync(ct);
    }

    public static string RuntimeConnection(string adminConnection, string password) => new NpgsqlConnectionStringBuilder(adminConnection)
        { Username = RuntimeRole, Password = password }.ConnectionString;
}



