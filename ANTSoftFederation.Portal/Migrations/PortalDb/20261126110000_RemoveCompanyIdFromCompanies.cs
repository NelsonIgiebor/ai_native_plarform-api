using SorteFederation.ANTApplications.DataDbContext;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Portal.Migrations.PortalDb;

[DbContext(typeof(ANTSoftPortalDbContext))]
[Migration("20261126110000_RemoveCompanyIdFromCompanies")]
public sealed class RemoveCompanyIdFromCompanies : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CompanyId",
            table: "Companies");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "CompanyId",
            table: "Companies",
            type: "uuid",
            nullable: true);
    }
}
