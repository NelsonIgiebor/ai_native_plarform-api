using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UppaFederation.ANTApplications.DataDbContext;

namespace UppaFederation.Portal.Migrations.PortalDb;

[DbContext(typeof(UppaPortalDbContext))]
[Migration("20261210100100_AddBuilderTenantMetricsProjection")]
public sealed class AddBuilderTenantMetricsProjection : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BuilderTenantMetricsProjections",
            columns: table => new
            {
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                ApplicationsTotal = table.Column<int>(type: "integer", nullable: false),
                ApplicationsActive = table.Column<int>(type: "integer", nullable: false),
                ApplicationsPassive = table.Column<int>(type: "integer", nullable: false),
                ApplicationsPublished = table.Column<int>(type: "integer", nullable: false),
                ApplicationsDraft = table.Column<int>(type: "integer", nullable: false),
                ApplicationsArchived = table.Column<int>(type: "integer", nullable: false),
                UsersTotal = table.Column<int>(type: "integer", nullable: false),
                UsersActive = table.Column<int>(type: "integer", nullable: false),
                UsersInactive = table.Column<int>(type: "integer", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_BuilderTenantMetricsProjections", x => x.TenantId));
        migrationBuilder.CreateTable(
            name: "BuilderTenantMetricsEventReceipts",
            columns: table => new
            {
                EventId = table.Column<Guid>(type: "uuid", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_BuilderTenantMetricsEventReceipts", x => x.EventId));
        migrationBuilder.CreateIndex(name: "IX_BuilderTenantMetricsEventReceipts_TenantId",
            table: "BuilderTenantMetricsEventReceipts", column: "TenantId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "BuilderTenantMetricsEventReceipts");
        migrationBuilder.DropTable(name: "BuilderTenantMetricsProjections");
    }
}
