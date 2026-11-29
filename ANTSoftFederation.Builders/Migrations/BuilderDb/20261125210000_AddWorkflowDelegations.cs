using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125210000_AddWorkflowDelegations")]
public sealed class AddWorkflowDelegations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkflowDelegations",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                DelegatorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                DelegateUserId = table.Column<Guid>(type: "uuid", nullable: false),
                StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_WorkflowDelegations", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowDelegations_TenantId_ApplicationId_DelegatorUserId_StartsAt_EndsAt",
            schema: "builders", table: "WorkflowDelegations",
            columns: new[] { "TenantId", "ApplicationId", "DelegatorUserId", "StartsAt", "EndsAt" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowDelegations_TenantId_ApplicationId_DelegateUserId_StartsAt_EndsAt",
            schema: "builders", table: "WorkflowDelegations",
            columns: new[] { "TenantId", "ApplicationId", "DelegateUserId", "StartsAt", "EndsAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "WorkflowDelegations", schema: "builders");
}
