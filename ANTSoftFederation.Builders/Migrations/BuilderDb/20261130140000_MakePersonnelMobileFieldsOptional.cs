using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

public partial class MakePersonnelMobileFieldsOptional : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "EmailAddress",
            schema: "builders",
            table: "Personnels",
            type: "text",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "text");

        migrationBuilder.AlterColumn<string>(
            name: "MobilePassword",
            schema: "builders",
            table: "Personnels",
            type: "text",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "text");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE builders.\"Personnels\" SET \"EmailAddress\" = '' WHERE \"EmailAddress\" IS NULL");
        migrationBuilder.Sql("UPDATE builders.\"Personnels\" SET \"MobilePassword\" = '' WHERE \"MobilePassword\" IS NULL");

        migrationBuilder.AlterColumn<string>(
            name: "EmailAddress",
            schema: "builders",
            table: "Personnels",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "MobilePassword",
            schema: "builders",
            table: "Personnels",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);
    }
}
