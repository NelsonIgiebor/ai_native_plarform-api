using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

public partial class AddScheduledJobRunOutcome : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "LastRunSucceeded",
            schema: "builders",
            table: "ScheduledJobs",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastRunError",
            schema: "builders",
            table: "ScheduledJobs",
            type: "character varying(1000)",
            maxLength: 1000,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "LastRunSucceeded", schema: "builders", table: "ScheduledJobs");
        migrationBuilder.DropColumn(name: "LastRunError", schema: "builders", table: "ScheduledJobs");
    }
}
