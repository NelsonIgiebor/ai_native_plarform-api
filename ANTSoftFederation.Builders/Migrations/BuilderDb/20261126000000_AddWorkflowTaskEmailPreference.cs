using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261126000000_AddWorkflowTaskEmailPreference")]
public sealed class AddWorkflowTaskEmailPreference : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<bool>(
            name: "WorkflowTaskEmailEnabled",
            schema: "builders",
            table: "NotificationPreferences",
            type: "boolean",
            nullable: false,
            defaultValue: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "WorkflowTaskEmailEnabled",
            schema: "builders",
            table: "NotificationPreferences");
}
