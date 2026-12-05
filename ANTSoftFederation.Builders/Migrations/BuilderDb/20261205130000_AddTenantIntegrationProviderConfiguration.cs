using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261205130000_AddTenantIntegrationProviderConfiguration")]
public partial class AddTenantIntegrationProviderConfiguration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ProviderKey", schema: "builders", table: "TenantIntegrationConfiguration",
            type: "character varying(80)", maxLength: 80, nullable: false, defaultValue: "database.postgresql");
        migrationBuilder.AddColumn<string>(
            name: "ConfigurationJson", schema: "builders", table: "TenantIntegrationConfiguration",
            type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb");
        migrationBuilder.Sql("UPDATE builders.\"TenantIntegrationConfiguration\" SET \"ProviderKey\" = CASE WHEN \"IntegrationType\" = 2 THEN 'api.rest' ELSE 'database.postgresql' END;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ProviderKey", schema: "builders", table: "TenantIntegrationConfiguration");
        migrationBuilder.DropColumn(name: "ConfigurationJson", schema: "builders", table: "TenantIntegrationConfiguration");
    }
}
