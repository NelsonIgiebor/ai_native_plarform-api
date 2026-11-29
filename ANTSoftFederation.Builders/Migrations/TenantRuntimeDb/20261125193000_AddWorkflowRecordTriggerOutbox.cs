using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125193000_AddWorkflowRecordTriggerOutbox")]
public sealed class AddWorkflowRecordTriggerOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "TriggerEventId",
            schema: "builders_runtime",
            table: "WorkflowInstances",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TriggerDataJson",
            schema: "builders_runtime",
            table: "WorkflowInstances",
            type: "jsonb",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowInstances_TenantId_TriggerEventId",
            schema: "builders_runtime",
            table: "WorkflowInstances",
            columns: new[] { "TenantId", "TriggerEventId" },
            unique: true,
            filter: "\"TriggerEventId\" IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_WorkflowInstances_TenantId_TriggerEventId", schema: "builders_runtime", table: "WorkflowInstances");
        migrationBuilder.DropColumn(name: "TriggerEventId", schema: "builders_runtime", table: "WorkflowInstances");
        migrationBuilder.DropColumn(name: "TriggerDataJson", schema: "builders_runtime", table: "WorkflowInstances");
    }
}
