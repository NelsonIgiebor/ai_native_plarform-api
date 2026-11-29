using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125190000_AddRuleVersionHistory")]
public sealed class AddRuleVersionHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RuleVersions",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RuleId = table.Column<Guid>(type: "uuid", nullable: false),
                ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                Key = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                DefinitionJson = table.Column<string>(type: "jsonb", nullable: false),
                Enabled = table.Column<bool>(type: "boolean", nullable: false),
                ChangeType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_RuleVersions", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_RuleVersions_TenantId_RuleId_Revision",
            schema: "builders", table: "RuleVersions",
            columns: new[] { "TenantId", "RuleId", "Revision" }, unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_RuleVersions_TenantId_ApplicationId_RuleId_CreatedAt",
            schema: "builders", table: "RuleVersions",
            columns: new[] { "TenantId", "ApplicationId", "RuleId", "CreatedAt" });

        // Preserve the current state of pre-existing rules as their first available
        // revision. Earlier edits cannot be reconstructed, but this gives every
        // existing rule a useful point-in-time restore target after upgrade.
        migrationBuilder.Sql("""
            INSERT INTO builders."RuleVersions"
                ("Id", "RuleId", "ApplicationId", "Revision", "Key", "Name", "DefinitionJson", "Enabled", "ChangeType",
                 "TenantId", "CreatedAt", "UpdatedAt", "Version", "CreatedByUserId", "UpdatedByUserId", "RecordState")
            SELECT gen_random_uuid(), rule."Id", rule."ApplicationId", rule."Version", rule."Key", rule."Name",
                   rule."DefinitionJson", rule."Enabled", 'baseline', rule."TenantId", CURRENT_TIMESTAMP,
                   CURRENT_TIMESTAMP, 1, rule."UpdatedByUserId", rule."UpdatedByUserId", rule."RecordState"
            FROM builders."Rules" AS rule
            WHERE rule."RecordState" = 1
            ON CONFLICT ("TenantId", "RuleId", "Revision") DO NOTHING;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "RuleVersions", schema: "builders");
}
