using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125240000_AddRoleWorkflowDelegations")]
public sealed class AddRoleWorkflowDelegations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "DelegatorUserId",
            schema: "builders",
            table: "WorkflowDelegations",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "DelegatorRole",
            schema: "builders",
            table: "WorkflowDelegations",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowDelegations_TenantId_ApplicationId_DelegatorRole_StartsAt_EndsAt",
            schema: "builders",
            table: "WorkflowDelegations",
            columns: new[] { "TenantId", "ApplicationId", "DelegatorRole", "StartsAt", "EndsAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_WorkflowDelegations_TenantId_ApplicationId_DelegatorRole_StartsAt_EndsAt",
            schema: "builders",
            table: "WorkflowDelegations");

        migrationBuilder.DropColumn(name: "DelegatorRole", schema: "builders", table: "WorkflowDelegations");

        migrationBuilder.AlterColumn<Guid>(
            name: "DelegatorUserId",
            schema: "builders",
            table: "WorkflowDelegations",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid?),
            oldType: "uuid",
            oldNullable: true);
    }
}
