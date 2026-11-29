using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125170000_AddAiApplicationProposals")]
public sealed class AddAiApplicationProposals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AiApplicationProposals",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ApplicationId = table.Column<Guid>(type: "uuid", nullable: true),
                OwnerUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Purpose = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                PromptSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Provider = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                Model = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                ProposalJson = table.Column<string>(type: "jsonb", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AcceptedResourceId = table.Column<Guid>(type: "uuid", nullable: true),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_AiApplicationProposals", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_AiApplicationProposals_TenantId_OwnerUserId_Status_ExpiresAt",
            schema: "builders", table: "AiApplicationProposals",
            columns: new[] { "TenantId", "OwnerUserId", "Status", "ExpiresAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "AiApplicationProposals", schema: "builders");
    }
}
