
namespace SorteFederation.Identity.Api.Accounts;

public sealed class IntegrationCredentialService(IdentityDbContext db, TimeProvider clock)
{
    public async Task<object> CreateAsync(CreateIntegrationRequest request, TenantActor actor, CancellationToken ct)
    {
        if (!IdentityInput.NameValid(request.Name) || request.ExpiresAt <= clock.GetUtcNow() || request.ExpiresAt > clock.GetUtcNow().AddDays(365))
            throw new IdentityFailure(400, "Provide a name and an expiry within one year.");
        if (request.Permissions is null || request.Permissions.Length > 100 || !request.Permissions.Any(p => p is "api.access" or "mcp.access") ||
            request.Permissions.Any(p => !PermissionResolver.TenantPermissions.Contains(p) || !actor.Permissions.Contains(p)))
            throw new IdentityFailure(403, "Select API or MCP access and only tenant permissions you hold.");
        var id = Guid.NewGuid(); var userId = Guid.NewGuid(); var username = $"api_{id:N}";
        var secret = TokenIssuer.RandomToken(); var email = $"{id:N}@integrations.sorte.local";
        db.Users.Add(new()
        {
            Id = userId, TenantId = actor.TenantId, IsServiceAccount = true,
            Username = username, NormalizedUsername = IdentityInput.Normalize(username),
            Email = email, NormalizedEmail = IdentityInput.Normalize(email), DisplayName = request.Name.Trim(), PasswordHash = ""
        });
        db.UserPermissions.AddRange(request.Permissions.Distinct().Select(p => new UserPermission { TenantId = actor.TenantId, UserId = userId, PermissionId = p }));
        db.IntegrationCredentials.Add(new()
        {
            Id = id, UserId = userId, TenantId = actor.TenantId, Name = request.Name.Trim(), Username = username,
            SecretHash = TokenIssuer.HashToken(secret), ExpiresAt = request.ExpiresAt.ToUniversalTime()
        });
        db.Audit(actor.TenantId, actor.UserId, "integrations.credentials.created", clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return new { id, userId, username, secret, expiresAt = request.ExpiresAt, permissions = request.Permissions.Distinct().ToArray() };
    }

    public async Task RevokeAsync(Guid id, TenantActor actor, CancellationToken ct)
    {
        var credential = await db.IntegrationCredentials.SingleOrDefaultAsync(x => x.Id == id && x.TenantId == actor.TenantId, ct)
            ?? throw new IdentityFailure(404, "Integration credential not found.");
        credential.RevokedAt = clock.GetUtcNow();
        var user = await db.Users.SingleAsync(x => x.Id == credential.UserId, ct);
        user.Disabled = true; user.PermissionVersion++;
        db.Audit(actor.TenantId, actor.UserId, "integrations.credentials.revoked", clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }
}
