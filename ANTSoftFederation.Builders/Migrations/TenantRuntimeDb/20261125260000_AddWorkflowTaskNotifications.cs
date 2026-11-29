using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125260000_AddWorkflowTaskNotifications")]
public sealed class AddWorkflowTaskNotifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "NotificationLeaseId",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NotificationLeaseAt",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NotificationRetryAt",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NotificationSentAt",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "NotificationGeneration",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "NotificationAttempts",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "NotificationLastError",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "character varying(4000)",
            maxLength: 4000,
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE builders_runtime."WorkflowTasks"
            SET "NotificationSentAt" = "CreatedAt"
            WHERE "NotificationSentAt" IS NULL;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowTasks_TenantId_NotificationSentAt_NotificationRetryAt_NotificationLeaseAt",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            columns: new[] { "TenantId", "NotificationSentAt", "NotificationRetryAt", "NotificationLeaseAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_WorkflowTasks_TenantId_NotificationSentAt_NotificationRetryAt_NotificationLeaseAt",
            schema: "builders_runtime",
            table: "WorkflowTasks");
        migrationBuilder.DropColumn("NotificationLeaseId", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("NotificationLeaseAt", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("NotificationRetryAt", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("NotificationSentAt", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("NotificationGeneration", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("NotificationAttempts", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("NotificationLastError", "WorkflowTasks", "builders_runtime");
    }
}
