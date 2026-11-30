
namespace SorteFederation.Identity.Api;

public sealed class LocalBasicCredentialVerifier(IdentityDbContext db, PermissionResolver permissions, TokenIssuer tokens, TimeProvider clock)
    : IBasicCredentialVerifier
{
    public async Task<BasicIdentity?> VerifyAsync(string username, string secret, CancellationToken ct)
    {
        if (username.Length > 128 || secret.Length > 128) return null;
        var credential = await db.IntegrationCredentials.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Username == username, ct);
        var expected = credential is null ? new byte[32] : Convert.FromHexString(credential.SecretHash);
        var valid = CryptographicOperations.FixedTimeEquals(expected, SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        if (!valid || credential is null || credential.RevokedAt is not null || credential.ExpiresAt <= clock.GetUtcNow()) return null;
        await using var transaction = await db.BeginTenantAsync(credential.TenantId, ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == credential.UserId, ct);
        if (user is null || user.Disabled || !user.IsServiceAccount || user.IsSystemAdmin || user.TwoFactorEnabled) return null;
        var access = await permissions.ResolveAsync(user.Id, ct);
        if (!access.Permissions.Any(p => p is "api.access" or "mcp.access")) return null;
        var token = tokens.Issue(user, access, false, credential.Id, clock.GetUtcNow());
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new JsonWebToken(token).Claims, BasicAuthenticationHandler.SchemeName, "name", "role"));
        await transaction.CommitAsync(ct);
        // Scoped HTTP handlers may establish the same tenant context in a fresh transaction.
        return new(principal, token);
    }
}
