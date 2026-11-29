using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125230000_AddScheduledJobStorageId")]
public sealed class AddScheduledJobStorageId : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "SchedulerJobId",
            schema: "builders",
            table: "ScheduledJobs",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "SchedulerJobId",
            schema: "builders",
            table: "ScheduledJobs");
}
