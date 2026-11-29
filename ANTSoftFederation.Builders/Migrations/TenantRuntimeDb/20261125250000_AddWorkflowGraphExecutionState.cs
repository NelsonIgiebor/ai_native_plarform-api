using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125250000_AddWorkflowGraphExecutionState")]
public sealed class AddWorkflowGraphExecutionState : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ExecutionStateJson",
            schema: "builders_runtime",
            table: "WorkflowInstances",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'{}'::jsonb");

        migrationBuilder.AddColumn<string>(
            name: "ExecutionContextJson",
            schema: "builders_runtime",
            table: "WorkflowTasks",
            type: "jsonb",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ExecutionContextJson",
            schema: "builders_runtime",
            table: "WorkflowActions",
            type: "jsonb",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ExecutionStateJson", "WorkflowInstances", "builders_runtime");
        migrationBuilder.DropColumn("ExecutionContextJson", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("ExecutionContextJson", "WorkflowActions", "builders_runtime");
    }
}
