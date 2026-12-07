using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UppaFederation.Builders.Migrations.BuilderDb;

/// <inheritdoc />
public partial class _20261207174554_AddCanonicalErpMappingFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CanonicalEntityKey",
            schema: "builders",
            table: "TenantTableMapping",
            type: "character varying(80)",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CanonicalFieldKey",
            schema: "builders",
            table: "TenantTableMapping",
            type: "character varying(120)",
            maxLength: 120,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TransformationJson",
            schema: "builders",
            table: "TenantTableMapping",
            type: "jsonb",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_TenantTableMapping_TenantIntegrationConfigurationId_Canonic~",
            schema: "builders",
            table: "TenantTableMapping",
            columns: new[] { "TenantIntegrationConfigurationId", "CanonicalEntityKey", "CanonicalFieldKey" },
            unique: true,
            filter: "\"CanonicalEntityKey\" IS NOT NULL AND \"CanonicalFieldKey\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_TenantTableMapping_TenantIntegrationConfigurationId_Canonic~",
            schema: "builders",
            table: "TenantTableMapping");

        migrationBuilder.DropColumn(
            name: "CanonicalEntityKey",
            schema: "builders",
            table: "TenantTableMapping");

        migrationBuilder.DropColumn(
            name: "CanonicalFieldKey",
            schema: "builders",
            table: "TenantTableMapping");

        migrationBuilder.DropColumn(
            name: "TransformationJson",
            schema: "builders",
            table: "TenantTableMapping");

    }
}
