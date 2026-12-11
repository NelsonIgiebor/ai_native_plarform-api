using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UppaFederation.Builders.Data;

#nullable disable

namespace UppaFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261211090000_AddRecordCursorIndex")]
public sealed class AddRecordCursorIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateIndex(
            name: "IX_Records_TenantId_ObjectId_Id",
            schema: "builders_runtime",
            table: "Records",
            columns: new[] { "TenantId", "ObjectId", "Id" });

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropIndex(
            name: "IX_Records_TenantId_ObjectId_Id",
            schema: "builders_runtime",
            table: "Records");
}
