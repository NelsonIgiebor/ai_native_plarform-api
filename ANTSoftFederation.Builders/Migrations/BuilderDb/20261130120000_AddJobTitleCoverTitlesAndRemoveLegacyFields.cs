using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

public partial class AddJobTitleCoverTitlesAndRemoveLegacyFields : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string[]>(
            name: "CoverJobTitles",
            schema: "builders",
            table: "JobTitles",
            type: "text[]",
            nullable: true);

        migrationBuilder.DropColumn(name: "ApplyPenalty", schema: "builders", table: "JobTitles");
        migrationBuilder.DropColumn(name: "ApplyScore", schema: "builders", table: "JobTitles");
        migrationBuilder.DropColumn(name: "ExcludeFromTracking", schema: "builders", table: "JobTitles");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "ApplyPenalty",
            schema: "builders",
            table: "JobTitles",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ApplyScore",
            schema: "builders",
            table: "JobTitles",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "ExcludeFromTracking",
            schema: "builders",
            table: "JobTitles",
            type: "boolean",
            nullable: true);

        migrationBuilder.DropColumn(name: "CoverJobTitles", schema: "builders", table: "JobTitles");
    }
}
