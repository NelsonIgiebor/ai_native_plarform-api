using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125200000_CreateWorkflowTriggerOutbox")]
public sealed class CreateWorkflowTriggerOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkflowTriggerOutbox",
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
                WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                ObjectId = table.Column<Guid>(type: "uuid", nullable: false),
                RecordId = table.Column<Guid>(type: "uuid", nullable: false),
                EventName = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                RecordVersion = table.Column<int>(type: "integer", nullable: false),
                DataJson = table.Column<string>(type: "jsonb", nullable: false),
                ActorUserId = table.Column<string>(type: "text", nullable: true),
                Status = table.Column<int>(type: "integer", nullable: false),
                LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                RetryAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_WorkflowTriggerOutbox", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowTriggerOutbox_TenantId_Status_RetryAt",
            schema: "builders_runtime",
            table: "WorkflowTriggerOutbox",
            columns: new[] { "TenantId", "Status", "RetryAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "WorkflowTriggerOutbox", schema: "builders_runtime");
}
