using Microsoft.EntityFrameworkCore; 

namespace SorteFederation.Identity.Api.Persistence;

public static class SystemAdminSeed
{
    // Only the privileged migration process calls this. Never exposed as an HTTP action.
    public static async Task SeedAsync(string adminConnection, string username, string password, CancellationToken ct = default)
    {
        await using var db = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(adminConnection).Options);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(91724002)", ct);
        if (!await db.Users.IgnoreQueryFilters().AnyAsync(x => x.IsSystemAdmin, ct))
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) throw new InvalidOperationException("SystemAdmin bootstrap credentials are required.");
            var id = Guid.NewGuid();
            db.Users.Add(new()
            {
                Id = id, Username = username, NormalizedUsername = IdentityInput.Normalize(username),
                Email = "sysadmin@sorte.local", NormalizedEmail = "SYSADMIN@SORTE.LOCAL", DisplayName = "System Administrator",
                IsSystemAdmin = true, TenantId = null, PasswordHash = new PasswordHasher().Hash(password)
            });
            db.SystemUserRoles.Add(new() { UserId = id, RoleId = "SystemAdmin" });
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }
}
