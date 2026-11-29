using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb;

[DbContext(typeof(BuilderDbContext))]
[Migration("20261125250000_AddRulePlatformEventScope")]
public sealed class AddRulePlatformEventScope : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ApplicationId",
            schema: "builders",
            table: "PlatformEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "RuleId",
            schema: "builders",
            table: "PlatformEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE builders."PlatformEvents" AS event
            SET "ApplicationId" = rule."ApplicationId",
                "RuleId" = rule."Id"
            FROM builders."Rules" AS rule
            WHERE event."TenantId" = rule."TenantId"
              AND event."Type" IN ('notification.send', 'workflow.start', 'event.audit', 'event.publish')
              AND lower(event."PayloadJson" ->> 'ruleId') = lower(rule."Id"::text);
            """);

        migrationBuilder.CreateIndex(
            name: "IX_PlatformEvents_TenantId_ApplicationId_RuleId_Status_CreatedAt",
            schema: "builders",
            table: "PlatformEvents",
            columns: new[] { "TenantId", "ApplicationId", "RuleId", "Status", "CreatedAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PlatformEvents_TenantId_ApplicationId_RuleId_Status_CreatedAt",
            schema: "builders",
            table: "PlatformEvents");

        migrationBuilder.DropColumn(name: "ApplicationId", schema: "builders", table: "PlatformEvents");
        migrationBuilder.DropColumn(name: "RuleId", schema: "builders", table: "PlatformEvents");
    }
}
