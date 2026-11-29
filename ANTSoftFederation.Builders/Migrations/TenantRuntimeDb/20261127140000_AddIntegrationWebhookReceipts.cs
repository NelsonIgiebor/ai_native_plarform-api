using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261127140000_AddIntegrationWebhookReceipts")]
public sealed class AddIntegrationWebhookReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WebhookReceipts",
            schema: "builders_runtime",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false),
                ConnectorId = table.Column<Guid>(type: "uuid", nullable: false),
                DeliveryId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                BodySha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RecordId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_WebhookReceipts", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_WebhookReceipts_TenantId_ConnectorId_DeliveryId",
            schema: "builders_runtime",
            table: "WebhookReceipts",
            columns: new[] { "TenantId", "ConnectorId", "DeliveryId" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "WebhookReceipts", schema: "builders_runtime");
}
