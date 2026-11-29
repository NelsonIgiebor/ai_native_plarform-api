using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SorteFederation.Builders.Data;

#nullable disable

namespace SorteFederation.Builders.Migrations.TenantRuntimeDb;

[DbContext(typeof(TenantRuntimeDbContext))]
[Migration("20261125290000_SyncWorkflowConcurrencyTokens")]
public sealed class SyncWorkflowConcurrencyTokens : Migration
{
    // Version is a client-side EF concurrency token; it does not require a schema change.
    // This migration records the model snapshot alignment for the runtime context.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }
}
