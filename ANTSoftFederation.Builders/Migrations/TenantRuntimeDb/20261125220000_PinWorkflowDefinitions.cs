using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125220000_PinWorkflowDefinitions")]
public sealed class PinWorkflowDefinitions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "WorkflowDefinitionJson",
            schema: "builders_runtime",
            table: "WorkflowInstances",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "WorkflowDefinitionJson",
            schema: "builders_runtime",
            table: "WorkflowTriggerOutbox",
            type: "jsonb",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE builders_runtime."WorkflowInstances" AS instance
            SET "WorkflowDefinitionJson" = workflow."DefinitionJson"
            FROM builders."Workflows" AS workflow
            WHERE workflow."Id" = instance."WorkflowId"
              AND workflow."TenantId" = instance."TenantId"
              AND instance."WorkflowDefinitionJson" IS NULL;
            """);

        migrationBuilder.Sql("""
            UPDATE builders_runtime."WorkflowTriggerOutbox" AS trigger_event
            SET "WorkflowDefinitionJson" = workflow."DefinitionJson"
            FROM builders."Workflows" AS workflow
            WHERE workflow."Id" = trigger_event."WorkflowId"
              AND workflow."TenantId" = trigger_event."TenantId"
              AND trigger_event."WorkflowDefinitionJson" IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "WorkflowDefinitionJson",
            schema: "builders_runtime",
            table: "WorkflowInstances");

        migrationBuilder.DropColumn(
            name: "WorkflowDefinitionJson",
            schema: "builders_runtime",
            table: "WorkflowTriggerOutbox");
    }
}
