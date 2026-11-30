 
namespace SorteFederation.Identity.Api.Security;

public sealed class TokenIssuer(IServiceScopeFactory scopeFactory, IDataProtectionProvider protection) : IDisposable
{
    public const string Issuer = "https://identity.sorte.local";
    public const string Audience = "sorte-platform";
    private ECDsa? key;
    private string keyId = "";
    private SecurityKey publicKey = null!;
    private readonly object gate = new();
    public SecurityKey PublicKey
    {
        get
        {
            return publicKey;
        }
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var protector = protection.CreateProtector("Sorte.Identity.SigningKey.v1");
        var record = await db.SigningKeys.SingleOrDefaultAsync(x => x.Id == "active", ct);
        if (record is null)
        {
            using var generated = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            record = new() { KeyId = Guid.NewGuid().ToString("N"), ProtectedPrivateKey = protector.Protect(Convert.ToBase64String(generated.ExportPkcs8PrivateKey())) };
            db.SigningKeys.Add(record);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505" })
            {
                db.ChangeTracker.Clear(); record = await db.SigningKeys.SingleAsync(x => x.Id == "active", ct);
            }
        }
        key = ECDsa.Create();
        var bytes = Convert.FromBase64String(protector.Unprotect(record.ProtectedPrivateKey));
        try { key.ImportPkcs8PrivateKey(bytes, out _); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        keyId = record.KeyId;
        var parameters = key.ExportParameters(false);
        publicKey = new JsonWebKey { Kty = "EC", Crv = "P-256", Use = "sig", Alg = "ES256", Kid = keyId,
            X = Base64UrlEncoder.Encode(parameters.Q.X), Y = Base64UrlEncoder.Encode(parameters.Q.Y) };
    }

    public string Issue(IdentityUser user, EffectiveAccess access, bool mfaVerified, Guid familyId, DateTimeOffset now)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Id.ToString(), ["email"] = user.Email, ["name"] = user.DisplayName,
            ["preferred_username"] = user.Username, ["role"] = user.IsSystemAdmin ? new[] { "SystemAdmin" } : access.IsTenantAdmin ? new[] { "TenantAdmin" } : Array.Empty<string>(),
            ["permission_version"] = user.PermissionVersion, ["permissions"] = access.Permissions,
            ["account_kind"] = user.IsSystemAdmin ? "System" : access.AccountKind,
            ["system_admin"] = user.IsSystemAdmin, ["tenant_admin"] = access.IsTenantAdmin,
            ["mfa_enabled"] = user.TwoFactorEnabled, ["amr"] = mfaVerified ? new[] { "pwd", "otp" } : new[] { "pwd" },
            ["sid"] = familyId.ToString(), ["jti"] = Guid.NewGuid().ToString("N")
        };
        if (user.TenantId is { } tenantId) claims["tenant_id"] = tenantId.ToString();
        lock (gate)
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer, Audience = Audience, IssuedAt = now.UtcDateTime, NotBefore = now.UtcDateTime,
                Expires = now.AddMinutes(10).UtcDateTime, Claims = claims,
                SigningCredentials = new SigningCredentials(new ECDsaSecurityKey(key!) { KeyId = keyId }, SecurityAlgorithms.EcdsaSha256)
            });
    }

    public object Jwks()
    {
        lock (gate)
        {
            var p = key!.ExportParameters(false);
            return new { keys = new[] { new { kty = "EC", crv = "P-256", use = "sig", alg = "ES256", kid = keyId, x = Base64UrlEncoder.Encode(p.Q.X), y = Base64UrlEncoder.Encode(p.Q.Y) } } };
        }
    }

    public static string RandomToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
    public static string HashToken(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public void Dispose() => key?.Dispose();
}

