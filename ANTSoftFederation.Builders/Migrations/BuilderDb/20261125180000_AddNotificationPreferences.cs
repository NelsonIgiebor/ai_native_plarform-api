using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125180000_AddNotificationPreferences")]
public sealed class AddNotificationPreferences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NotificationPreferences",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RecipientId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                InAppEnabled = table.Column<bool>(type: "boolean", nullable: false),
                WorkflowTaskEnabled = table.Column<bool>(type: "boolean", nullable: false),
                WorkflowReminderEnabled = table.Column<bool>(type: "boolean", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_NotificationPreferences", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_NotificationPreferences_TenantId_RecipientId",
            schema: "builders",
            table: "NotificationPreferences",
            columns: new[] { "TenantId", "RecipientId" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "NotificationPreferences", schema: "builders");
}
