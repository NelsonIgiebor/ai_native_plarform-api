using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UppaFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261207100000_AddScheduledJobRunHistory")]
public sealed class AddScheduledJobRunHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ScheduledJobRuns",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                JobId = table.Column<Guid>(type: "uuid", nullable: false),
                ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                TenantName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                ApplicationName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                JobName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                ActionType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AttemptCount = table.Column<int>(type: "integer", nullable: false),
                ErrorSummary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_ScheduledJobRuns", x => x.Id));

        migrationBuilder.CreateIndex(name: "IX_ScheduledJobRuns_TenantId_StartedAt",
            schema: "builders", table: "ScheduledJobRuns", columns: new[] { "TenantId", "StartedAt" });
        migrationBuilder.CreateIndex(name: "IX_ScheduledJobRuns_TenantId_ApplicationId_StartedAt",
            schema: "builders", table: "ScheduledJobRuns", columns: new[] { "TenantId", "ApplicationId", "StartedAt" });
        migrationBuilder.CreateIndex(name: "IX_ScheduledJobRuns_TenantId_JobId_StartedAt",
            schema: "builders", table: "ScheduledJobRuns", columns: new[] { "TenantId", "JobId", "StartedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "ScheduledJobRuns", schema: "builders");
}
