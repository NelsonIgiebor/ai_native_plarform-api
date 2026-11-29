using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125160000_AddWorkflowActionOutbox")]
public sealed class AddWorkflowActionOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkflowActions",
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
                WorkflowInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                NodeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                NodeType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                RetryAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkflowActions", x => x.Id);
                table.ForeignKey(
                    name: "FK_WorkflowActions_WorkflowInstances_WorkflowInstanceId",
                    column: x => x.WorkflowInstanceId,
                    principalSchema: "builders_runtime",
                    principalTable: "WorkflowInstances",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowActions_WorkflowInstanceId",
            schema: "builders_runtime",
            table: "WorkflowActions",
            column: "WorkflowInstanceId");

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowActions_TenantId_Status_RetryAt",
            schema: "builders_runtime",
            table: "WorkflowActions",
            columns: new[] { "TenantId", "Status", "RetryAt" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowActions_TenantId_WorkflowInstanceId_NodeId",
            schema: "builders_runtime",
            table: "WorkflowActions",
            columns: new[] { "TenantId", "WorkflowInstanceId", "NodeId" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "WorkflowActions", schema: "builders_runtime");
    }
}
