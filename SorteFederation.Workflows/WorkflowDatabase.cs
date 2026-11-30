using SorteFederation.Messaging;
using Hangfire.PostgreSql;
using Npgsql;
using Hangfire.PostgreSql.Factories;

namespace SorteFederation.Workflows;

public static class WorkflowDatabase
{
    public const string RuntimeRole = "sorte_workflow_runtime";
    public static async Task InitializeAsync(string adminConnection, string runtimePassword, CancellationToken ct = default)
    {
        if (runtimePassword.Length < 24) throw new InvalidOperationException("Use a generated workflow password.");
        // Only the migration process has the owner connection and can install/upgrade the Hangfire schema.
        var options = new PostgreSqlStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = true };
        _ = new PostgreSqlStorage(new NpgsqlConnectionFactory(adminConnection, options, null), options);
        await using var connection = new NpgsqlConnection(adminConnection); await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var create = new NpgsqlCommand("""
            SELECT pg_advisory_xact_lock(91724003);
            DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'sorte_workflow_runtime') THEN
                CREATE ROLE sorte_workflow_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;
            END IF; END $$;
            """, connection, transaction)) await create.ExecuteNonQueryAsync(ct);
        await using var format = new NpgsqlCommand("SELECT format('ALTER ROLE sorte_workflow_runtime NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L', @password)", connection, transaction);
        format.Parameters.AddWithValue("password", runtimePassword);
        await using (var password = new NpgsqlCommand((string)(await format.ExecuteScalarAsync(ct))!, connection, transaction)) await password.ExecuteNonQueryAsync(ct);
        await using (var grants = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS execution;
            CREATE TABLE IF NOT EXISTS execution.schedules (
                tenant_id uuid NOT NULL, id uuid NOT NULL, revision integer NOT NULL,
                cron text NOT NULL, time_zone text NOT NULL, enabled boolean NOT NULL,
                envelope text NOT NULL, definition jsonb NOT NULL,
                applied_revision integer NOT NULL DEFAULT 0, reconcile_attempts integer NOT NULL DEFAULT 0,
                retry_at timestamptz, last_error text, updated_at timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY(tenant_id,id)
            );
            CREATE INDEX IF NOT EXISTS schedules_pending ON execution.schedules(updated_at) WHERE revision<>applied_revision;
            ALTER TABLE execution.schedules ADD COLUMN IF NOT EXISTS reconcile_attempts integer NOT NULL DEFAULT 0;
            ALTER TABLE execution.schedules ADD COLUMN IF NOT EXISTS retry_at timestamptz;
            ALTER TABLE execution.schedules ADD COLUMN IF NOT EXISTS last_error text;
            ALTER TABLE execution.schedules ADD COLUMN IF NOT EXISTS task_type text NOT NULL DEFAULT 'rules.evaluate';
            CREATE INDEX IF NOT EXISTS schedules_due_pending ON execution.schedules(retry_at,updated_at) WHERE revision<>applied_revision;
            CREATE TABLE IF NOT EXISTS execution.email_deliveries (
                tenant_id uuid NOT NULL, dispatch_id text NOT NULL, state text NOT NULL,
                created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
                PRIMARY KEY(tenant_id,dispatch_id)
            );
            GRANT USAGE ON SCHEMA execution TO sorte_workflow_runtime;
            GRANT SELECT,INSERT,UPDATE ON execution.schedules TO sorte_workflow_runtime;
            GRANT SELECT,INSERT,UPDATE ON execution.email_deliveries TO sorte_workflow_runtime;
            GRANT USAGE ON SCHEMA hangfire TO sorte_workflow_runtime;
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA hangfire TO sorte_workflow_runtime;
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA hangfire TO sorte_workflow_runtime;
            GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA hangfire TO sorte_workflow_runtime;
            """, connection, transaction)) await grants.ExecuteNonQueryAsync(ct);
        using var processSchema=new StreamReader(typeof(WorkflowDatabase).Assembly.GetManifestResourceStream("sortePlatform.Workflows.process-schema.sql")!);
        await using(var schema=new NpgsqlCommand(await processSchema.ReadToEndAsync(ct),connection,transaction))await schema.ExecuteNonQueryAsync(ct);
        await MessagingDatabase.EnsureOutboxAsync(connection,transaction,RuntimeRole,ct);
        await transaction.CommitAsync(ct);
    }
    public static string RuntimeConnection(string owner, string password) => new NpgsqlConnectionStringBuilder(owner)
        { Username = RuntimeRole, Password = password, CommandTimeout = 3, Timeout = 3 }.ConnectionString;
}
