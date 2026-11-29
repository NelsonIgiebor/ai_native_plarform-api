using SorteFederation.ANTApplications.DataDbContext;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Portal.Migrations.PortalDb;

[DbContext(typeof(ANTSoftPortalDbContext))]
[Migration("20261128120000_AddUserApplicationAccess")]
public sealed class AddUserApplicationAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UserApplications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ANTFedUserId = table.Column<Guid>(type: "uuid", nullable: false),
                CompanyApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedBy = table.Column<string>(type: "text", nullable: true),
                UpdatedBy = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false),
                Tenant = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserApplications", x => x.Id);
                table.ForeignKey(
                    name: "FK_UserApplications_CompanyApplications_CompanyApplicationId",
                    column: x => x.CompanyApplicationId,
                    principalTable: "CompanyApplications",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_UserApplications_Users_ANTFedUserId",
                    column: x => x.ANTFedUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_UserApplications_ANTFedUserId_CompanyApplicationId",
            table: "UserApplications",
            columns: new[] { "ANTFedUserId", "CompanyApplicationId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_UserApplications_CompanyApplicationId",
            table: "UserApplications",
            column: "CompanyApplicationId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "UserApplications");
}
