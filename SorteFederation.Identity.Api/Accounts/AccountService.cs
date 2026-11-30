namespace SorteFederation.Identity.Api.Accounts;

public sealed partial class AccountService(IdentityDbContext db, PasswordHasher passwords, TokenIssuer tokens,
    PermissionResolver permissions, IDataProtectionProvider protection, TimeProvider clock)
{
    private readonly IDataProtector totpProtector = protection.CreateProtector("Sorte.Identity.Totp.v1");
    private static readonly string DummyPasswordHash = new PasswordHasher().Hash(TokenIssuer.RandomToken());
    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Length > 254 || request.Password is not { Length: > 0 and <= 128 }) throw new IdentityFailure(401, "Invalid credentials.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var normalized = IdentityInput.Normalize(request.Username); var mobile = IdentityInput.LoginMobile(request.Username);
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM identity.users WHERE normalized_username = {normalized} OR normalized_email = {normalized} OR mobile_number = {mobile} FOR UPDATE").IgnoreQueryFilters().SingleOrDefaultAsync(ct);
        var valid = passwords.Verify(request.Password, user?.PasswordHash ?? DummyPasswordHash);
        if (user is null || user.IsServiceAccount || user.Disabled || user.LockedUntil > Now || !valid)
        {
            if (user is { Disabled: false } && !(user.LockedUntil > Now))
            {
                user.FailedAttempts++;
                if (user.FailedAttempts >= 5) { user.LockedUntil = Now.AddMinutes(15); user.FailedAttempts = 0; }
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            throw new IdentityFailure(401, "Invalid credentials.");
        }
        user.FailedAttempts = 0; user.LockedUntil = null;
        if (user.TwoFactorEnabled)
        {
            var challenge = TokenIssuer.RandomToken();
            db.MfaChallenges.Add(new() { TokenHash = TokenIssuer.HashToken(challenge), UserId = user.Id, TenantId = user.TenantId, ExpiresAt = Now.AddMinutes(5) });
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
            return new(null, null, challenge);
        }
        var result = await SessionAsync(user, false, Guid.NewGuid(), Now.AddDays(30), ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<LoginResult> CompleteMfaAsync(MfaLoginRequest request, CancellationToken ct)
    {
        if (request.ChallengeToken is not { Length: > 0 and <= 100 } || request.Code is not { Length: > 0 and <= 100 }) throw new IdentityFailure(401, "Invalid second-factor challenge.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var hash = TokenIssuer.HashToken(request.ChallengeToken);
        var pending = await db.MfaChallenges.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (pending is null) throw new IdentityFailure(401, "Invalid second-factor challenge.");
        var user = await LockedUserAsync(pending.UserId, ct);
        var challenge = await db.MfaChallenges.FromSqlInterpolated($"SELECT * FROM identity.mfa_challenges WHERE token_hash = {hash} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (challenge is null || challenge.ConsumedAt is not null || challenge.ExpiresAt <= Now || challenge.Attempts >= 5) throw new IdentityFailure(401, "Invalid second-factor challenge.");
        if (user is null || user.Disabled || !user.TwoFactorEnabled || !await SecondFactorAsync(user, request.Code, ct))
        {
            challenge.Attempts++; await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
            throw new IdentityFailure(401, "Invalid second-factor challenge.");
        }
        challenge.ConsumedAt = Now;
        var result = await SessionAsync(user, true, Guid.NewGuid(), Now.AddDays(30), ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<LoginResult> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        if (refreshToken.Length is 0 or > 100) throw new IdentityFailure(401, "Invalid refresh token.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var hash = TokenIssuer.HashToken(refreshToken);
        var knownSession = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (knownSession is null) throw new IdentityFailure(401, "Invalid refresh token.");
        // All session issuance/revocation for an account serializes on its user row.
        // Read the token again after locking to observe concurrent rotations/reuse.
        var user = await LockedUserAsync(knownSession.UserId, ct);
        var session = await db.RefreshTokens.FromSqlInterpolated($"SELECT * FROM identity.refresh_tokens WHERE token_hash = {hash} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (session is null) throw new IdentityFailure(401, "Invalid refresh token.");
        if (session.ConsumedAt is not null || session.RevokedAt is not null || session.ExpiresAt <= Now)
        {
            await RevokeFamilyAsync(session.FamilyId, ct); await transaction.CommitAsync(ct);
            throw new IdentityFailure(401, "Invalid refresh token.");
        }
        if (user is null || user.Disabled || user.TwoFactorEnabled && !session.MfaVerified)
        {
            await RevokeFamilyAsync(session.FamilyId, ct); await transaction.CommitAsync(ct);
            throw new IdentityFailure(401, "Invalid refresh token.");
        }
        session.ConsumedAt = Now;
        var result = await SessionAsync(user, session.MfaVerified, session.FamilyId, session.ExpiresAt, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return result;
    }

    public async Task LogoutAsync(string? token, CancellationToken ct)
    {
        if (token is not { Length: > 0 and <= 100 }) return;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var hash = TokenIssuer.HashToken(token);
        var session = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (session is not null)
        {
            await LockedUserAsync(session.UserId, ct);
            await RevokeFamilyAsync(session.FamilyId, ct);
        }
        await transaction.CommitAsync(ct);
    }

    private Task RevokeFamilyAsync(Guid familyId, CancellationToken ct) => db.RefreshTokens.Where(x => x.FamilyId == familyId)
        .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedAt, Now), ct);

    private Task<IdentityUser?> LockedUserAsync(Guid id, CancellationToken ct) => db.Users
        .FromSqlInterpolated($"SELECT * FROM identity.users WHERE id = {id} FOR UPDATE").IgnoreQueryFilters().SingleOrDefaultAsync(ct);

    private async Task<LoginResult> SessionAsync(IdentityUser user, bool mfaVerified, Guid familyId, DateTimeOffset expiresAt, CancellationToken ct)
    {
        EffectiveAccess access;
        if (user.IsSystemAdmin)
        {
            if (!await db.SystemUserRoles.AnyAsync(x => x.UserId == user.Id && x.RoleId == "SystemAdmin", ct)) throw new IdentityFailure(401, "Account is unavailable.");
            access = new(false, PermissionResolver.SystemPermissions);
        }
        else
        {
            await db.UseTenantAsync(user.TenantId!.Value, ct);
            access = await permissions.ResolveAsync(user.Id, ct);
            db.Audit(user.TenantId.Value, user.Id, "auth.session.created", Now);
        }
        var refreshToken = TokenIssuer.RandomToken();
        db.RefreshTokens.Add(new() { TokenHash = TokenIssuer.HashToken(refreshToken), UserId = user.Id, TenantId = user.TenantId,
            FamilyId = familyId, ExpiresAt = expiresAt, MfaVerified = mfaVerified });
        return new(new(tokens.Issue(user, access, mfaVerified, familyId, Now)), refreshToken, null);
    }

    public async Task<object> EnrollAsync(Guid userId, PasswordProof request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await RequirePasswordAsync(userId, request.Password, ct);
        if (user.TwoFactorEnabled) throw new IdentityFailure(409, "Two-factor authentication is already enabled.");
        var secret = Totp.NewSecret(); user.PendingProtectedTotpSecret = totpProtector.Protect(secret);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return new { secret, provisioningUri = $"otpauth://totp/{Uri.EscapeDataString("Sorte:" + user.Username)}?secret={secret}&issuer=Sorte&algorithm=SHA1&digits=6&period=30" };
    }

    public async Task<string[]> EnableAsync(Guid userId, string code, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await LockedUserAsync(userId, ct) ?? throw new IdentityFailure(401, "Account is unavailable.");
        if (user.TwoFactorEnabled || user.PendingProtectedTotpSecret is null || code is null || Totp.Verify(totpProtector.Unprotect(user.PendingProtectedTotpSecret), code, Now, -1) is not { } step) throw new IdentityFailure(400, "Invalid enrollment code.");
        user.ProtectedTotpSecret = user.PendingProtectedTotpSecret; user.PendingProtectedTotpSecret = null;
        user.TwoFactorEnabled = true; user.LastTotpStep = step; user.PermissionVersion++;
        var codes = await ReplaceRecoveryCodesAsync(userId, ct);
        await RevokeUserSessionsAsync(userId, ct);
        await InvalidateChallengesAsync(userId, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return codes;
    }

    public async Task<string[]> RegenerateRecoveryAsync(Guid userId, MfaProof request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await RequirePasswordAsync(userId, request.Password, ct);
        if (!user.TwoFactorEnabled || !await SecondFactorAsync(user, request.Code, ct)) throw new IdentityFailure(400, "Invalid second factor.");
        var codes = await ReplaceRecoveryCodesAsync(userId, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return codes;
    }

    public async Task DisableMfaAsync(Guid userId, MfaProof request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await RequirePasswordAsync(userId, request.Password, ct);
        if (!user.TwoFactorEnabled || !await SecondFactorAsync(user, request.Code, ct)) throw new IdentityFailure(400, "Invalid second factor.");
        user.TwoFactorEnabled = false; user.ProtectedTotpSecret = null; user.PendingProtectedTotpSecret = null; user.LastTotpStep = -1; user.PermissionVersion++;
        await db.RecoveryCodes.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        await RevokeUserSessionsAsync(userId, ct);
        await InvalidateChallengesAsync(userId, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken ct)
    {
        if (!IdentityInput.PasswordValid(request.NewPassword) || request.NewPassword == request.CurrentPassword) throw new IdentityFailure(400, "Choose a different password of 16–128 characters.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await RequirePasswordAsync(userId, request.CurrentPassword, ct);
        user.PasswordHash = passwords.Hash(request.NewPassword); user.PermissionVersion++;
        await RevokeUserSessionsAsync(userId, ct);
        await InvalidateChallengesAsync(userId, ct);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    private async Task<IdentityUser> RequirePasswordAsync(Guid userId, string password, CancellationToken ct)
    {
        var user = await LockedUserAsync(userId, ct);
        if (user is null || user.Disabled || password is not { Length: > 0 and <= 128 } || !passwords.Verify(password, user.PasswordHash)) throw new IdentityFailure(400, "Invalid current password.");
        return user;
    }

    private async Task<bool> SecondFactorAsync(IdentityUser user, string? code, CancellationToken ct)
    {
        if (code is not { Length: > 0 and <= 100 } || user.ProtectedTotpSecret is null) return false;
        if (Totp.Verify(totpProtector.Unprotect(user.ProtectedTotpSecret), code, Now, user.LastTotpStep) is { } step)
        {
            user.LastTotpStep = step; return true;
        }
        var hash = TokenIssuer.HashToken(code);
        // Consume within the surrounding transaction, before a disable/regenerate
        // operation may delete the remaining codes. Avoid a second tracked delete.
        return await db.RecoveryCodes.Where(x => x.UserId == user.Id && x.CodeHash == hash).ExecuteDeleteAsync(ct) == 1;
    }

    private async Task<string[]> ReplaceRecoveryCodesAsync(Guid userId, CancellationToken ct)
    {
        await db.RecoveryCodes.Where(x => x.UserId == userId).ExecuteDeleteAsync(ct);
        var codes = Enumerable.Range(0, 8).Select(_ => TokenIssuer.RandomToken()).ToArray();
        db.RecoveryCodes.AddRange(codes.Select(code => new RecoveryCode { UserId = userId, CodeHash = TokenIssuer.HashToken(code) }));
        return codes;
    }

    public Task RevokeUserSessionsAsync(Guid userId, CancellationToken ct) => db.RefreshTokens.Where(x => x.UserId == userId)
        .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedAt, Now), ct);
    private Task InvalidateChallengesAsync(Guid userId, CancellationToken ct) => db.MfaChallenges.Where(x => x.UserId == userId && x.ConsumedAt == null)
        .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsumedAt, Now), ct);
}


