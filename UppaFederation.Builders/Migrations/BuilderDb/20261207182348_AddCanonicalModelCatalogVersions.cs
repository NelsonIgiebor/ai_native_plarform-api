using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UppaFederation.Builders.Migrations.BuilderDb;

/// <inheritdoc />
public partial class _20261207182348_AddCanonicalModelCatalogVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "CanonicalModelVersion",
            schema: "builders",
            table: "TenantTableMapping",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "CanonicalModelCatalogVersion",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                CatalogJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedByUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PublishedByUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CanonicalModelCatalogVersion", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CanonicalModelCatalogVersion_Status",
            schema: "builders",
            table: "CanonicalModelCatalogVersion",
            column: "Status",
            unique: true,
            filter: "\"Status\" = 'Draft'");

        migrationBuilder.CreateIndex(
            name: "IX_CanonicalModelCatalogVersion_Version",
            schema: "builders",
            table: "CanonicalModelCatalogVersion",
            column: "Version",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CanonicalModelCatalogVersion",
            schema: "builders");

        migrationBuilder.DropColumn(
            name: "CanonicalModelVersion",
            schema: "builders",
            table: "TenantTableMapping");
    }
}
