using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125270000_AddWorkflowTaskDecisionDetails")]
public sealed class AddWorkflowTaskDecisionDetails : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DecisionOutcome", schema: "builders_runtime", table: "WorkflowTasks",
            type: "character varying(32)", maxLength: 32, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DecisionComment", schema: "builders_runtime", table: "WorkflowTasks",
            type: "character varying(2000)", maxLength: 2000, nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DecidedByUserId", schema: "builders_runtime", table: "WorkflowTasks",
            type: "character varying(200)", maxLength: 200, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("DecisionOutcome", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("DecisionComment", "WorkflowTasks", "builders_runtime");
        migrationBuilder.DropColumn("DecidedByUserId", "WorkflowTasks", "builders_runtime");
    }
}
