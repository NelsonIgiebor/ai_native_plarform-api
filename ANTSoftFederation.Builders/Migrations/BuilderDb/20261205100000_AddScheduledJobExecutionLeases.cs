using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261205100000_AddScheduledJobExecutionLeases")]
public partial class AddScheduledJobExecutionLeases : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ExecutionLeaseId",
            schema: "builders",
            table: "ScheduledJobs",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ExecutionLeaseAt",
            schema: "builders",
            table: "ScheduledJobs",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ScheduledJobs_Enabled_ScheduleType_RunAt",
            schema: "builders",
            table: "ScheduledJobs",
            columns: new[] { "Enabled", "ScheduleType", "RunAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ScheduledJobs_Enabled_ScheduleType_RunAt",
            schema: "builders",
            table: "ScheduledJobs");

        migrationBuilder.DropColumn(name: "ExecutionLeaseId", schema: "builders", table: "ScheduledJobs");
        migrationBuilder.DropColumn(name: "ExecutionLeaseAt", schema: "builders", table: "ScheduledJobs");
    }
}
