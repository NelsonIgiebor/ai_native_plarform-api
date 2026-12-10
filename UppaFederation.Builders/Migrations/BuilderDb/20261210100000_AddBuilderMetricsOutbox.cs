using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UppaFederation.Builders.Data;

namespace UppaFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261210100000_AddBuilderMetricsOutbox")]
public sealed class AddBuilderMetricsOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "messaging");
        migrationBuilder.CreateTable(
            name: "outbox", schema: "messaging",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                envelope = table.Column<string>(type: "jsonb", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                published_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                next_attempt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table => table.PrimaryKey("PK_outbox", x => x.id));
        migrationBuilder.CreateIndex(name: "IX_outbox_pending", schema: "messaging", table: "outbox",
            column: "next_attempt", filter: "published_at IS NULL");
        migrationBuilder.CreateTable(
            name: "inbox", schema: "messaging",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                consumer = table.Column<string>(type: "text", nullable: false),
                message_id = table.Column<Guid>(type: "uuid", nullable: false),
                applied_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_inbox", x => new { x.tenant_id, x.consumer, x.message_id }));

        migrationBuilder.Sql("""
            WITH tenant_ids AS (
                SELECT "TenantId" FROM builders."Tenant" WHERE "RecordState" <> 3
                UNION
                SELECT "TenantId" FROM builders."Applications" WHERE "RecordState" <> 3
                UNION
                SELECT "TenantId" FROM builders."ApplicationUsers" WHERE "RecordState" <> 3
            ), app_counts AS (
                SELECT "TenantId", COUNT(*) FILTER (WHERE "RecordState" <> 3)::integer AS total,
                    COUNT(*) FILTER (WHERE "RecordState" = 1)::integer AS active,
                    COUNT(*) FILTER (WHERE "RecordState" NOT IN (1, 3))::integer AS passive,
                    COUNT(*) FILTER (WHERE "RecordState" <> 3 AND "Status" = 2)::integer AS published,
                    COUNT(*) FILTER (WHERE "RecordState" <> 3 AND "Status" = 1)::integer AS draft,
                    COUNT(*) FILTER (WHERE "RecordState" <> 3 AND "Status" = 3)::integer AS archived
                FROM builders."Applications" GROUP BY "TenantId"
            ), user_counts AS (
                SELECT "TenantId", COUNT(*) FILTER (WHERE "RecordState" <> 3)::integer AS total,
                    COUNT(*) FILTER (WHERE "RecordState" = 1 AND "IsActive" AND "DisabledAt" IS NULL)::integer AS active,
                    COUNT(*) FILTER (WHERE "RecordState" <> 3 AND NOT ("RecordState" = 1 AND "IsActive" AND "DisabledAt" IS NULL))::integer AS inactive
                FROM builders."ApplicationUsers" GROUP BY "TenantId"
            ), baseline AS (
                SELECT gen_random_uuid() AS event_id, t."TenantId" AS tenant_id,
                    COALESCE(a.total, 0) AS applications_total, COALESCE(a.active, 0) AS applications_active,
                    COALESCE(a.passive, 0) AS applications_passive, COALESCE(a.published, 0) AS applications_published,
                    COALESCE(a.draft, 0) AS applications_draft, COALESCE(a.archived, 0) AS applications_archived,
                    COALESCE(u.total, 0) AS users_total, COALESCE(u.active, 0) AS users_active, COALESCE(u.inactive, 0) AS users_inactive
                FROM tenant_ids t LEFT JOIN app_counts a USING ("TenantId") LEFT JOIN user_counts u USING ("TenantId")
            )
            INSERT INTO messaging.outbox (id, tenant_id, envelope, created_at, next_attempt, attempts)
            SELECT event_id, tenant_id, jsonb_build_object(
                'schemaVersion', 1, 'eventId', event_id, 'tenantId', tenant_id,
                'eventName', 'builder.tenant-metrics.delta.v1', 'userFacing', false, 'occurredAtUtc', now(),
                'data', jsonb_build_object(
                    'applicationsTotal', applications_total, 'applicationsActive', applications_active,
                    'applicationsPassive', applications_passive, 'applicationsPublished', applications_published,
                    'applicationsDraft', applications_draft, 'applicationsArchived', applications_archived,
                    'usersTotal', users_total, 'usersActive', users_active, 'usersInactive', users_inactive
                )
            ), now(), now(), 0 FROM baseline;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "inbox", schema: "messaging");
        migrationBuilder.DropTable(name: "outbox", schema: "messaging");
    }
}
