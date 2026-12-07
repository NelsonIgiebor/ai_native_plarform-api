using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UppaFederation.Builders.Migrations.BuilderDb;

/// <inheritdoc />
public partial class _20261207211241_AddBusinessVocabularyReleases : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BusinessVocabularyVersion",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                VocabularyJson = table.Column<string>(type: "jsonb", nullable: false),
                CreatedByUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PublishedByUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BusinessVocabularyVersion", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "TenantBusinessVocabularyVersion",
            schema: "builders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BaseSystemVersion = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                VocabularyJson = table.Column<string>(type: "jsonb", nullable: false),
                PublishedByUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedByUserId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                RecordState = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TenantBusinessVocabularyVersion", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BusinessVocabularyVersion_Status",
            schema: "builders",
            table: "BusinessVocabularyVersion",
            column: "Status",
            unique: true,
            filter: "\"Status\" = 'Draft'");

        migrationBuilder.CreateIndex(
            name: "IX_BusinessVocabularyVersion_Version",
            schema: "builders",
            table: "BusinessVocabularyVersion",
            column: "Version",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TenantBusinessVocabularyVersion_TenantId_Status",
            schema: "builders",
            table: "TenantBusinessVocabularyVersion",
            columns: new[] { "TenantId", "Status" },
            unique: true,
            filter: "\"Status\" = 'Draft'");

        migrationBuilder.CreateIndex(
            name: "IX_TenantBusinessVocabularyVersion_TenantId_Version",
            schema: "builders",
            table: "TenantBusinessVocabularyVersion",
            columns: new[] { "TenantId", "Version" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BusinessVocabularyVersion",
            schema: "builders");

        migrationBuilder.DropTable(
            name: "TenantBusinessVocabularyVersion",
            schema: "builders");
    }
}
