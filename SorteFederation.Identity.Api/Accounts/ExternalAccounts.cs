namespace SorteFederation.Identity.Api.Accounts;

public sealed record ExternalProof(string? Username = null, string? Password = null, string? Code = null, string? CaptchaToken = null);
public sealed partial class AccountService
{
    public async Task<string> CreateExternalGrantAsync(string provider, string subject, CancellationToken ct)
    {
        if (subject.Length is 0 or >255) throw new IdentityFailure(401,"Invalid provider identity.");
        await db.ExternalGrants.Where(x=>x.ExpiresAt < Now).ExecuteDeleteAsync(ct);
        var token = TokenIssuer.RandomToken();
        db.ExternalGrants.Add(new(){TokenHash=TokenIssuer.HashToken(token),Provider=provider,Subject=subject,ExpiresAt=Now.AddMinutes(subject=="__sorte_start__"?2:5)});
        await db.SaveChangesAsync(ct); return token;
    }
    public async Task ConsumeExternalStartAsync(string token,string provider,CancellationToken ct)
    {
        if(token.Length is 0 or >100) throw new IdentityFailure(400,"Complete human verification before social sign-in.");
        var hash=TokenIssuer.HashToken(token);
        if(await db.ExternalGrants.Where(x=>x.TokenHash==hash&&x.Provider==provider&&x.Subject=="__sorte_start__"&&x.ExpiresAt>Now).ExecuteDeleteAsync(ct)!=1)
            throw new IdentityFailure(400,"Restart social sign-in and complete human verification.");
    }
    public async Task<LoginResult> CompleteExternalAsync(string token, ExternalProof proof, CancellationToken ct)
    {
        if(token.Length is 0 or >100) throw new IdentityFailure(401,"Restart social sign-in.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var hash=TokenIssuer.HashToken(token);
        var grant=await db.ExternalGrants.FromSqlInterpolated($"SELECT * FROM identity.external_grants WHERE token_hash={hash} FOR UPDATE").SingleOrDefaultAsync(ct);
        if(grant is null || grant.ExpiresAt<=Now || grant.Attempts>=5) throw new IdentityFailure(401,"Restart social sign-in.");
        var link=await db.ExternalLogins.AsNoTracking().SingleOrDefaultAsync(x=>x.Provider==grant.Provider && x.Subject==grant.Subject,ct);
        IdentityUser? user; var factorVerified=false;
        if(link is null)
        {
            if(string.IsNullOrWhiteSpace(proof.Username)) throw new IdentityFailure(409,"Link this social identity using your existing workspace credentials.");
            if(proof.Username.Length>254 || proof.Password is not {Length:>0 and <=128}) throw new IdentityFailure(401,"Invalid workspace credentials.");
            var name=IdentityInput.Normalize(proof.Username); var mobile=IdentityInput.LoginMobile(proof.Username);
            user=await db.Users.FromSqlInterpolated($"SELECT * FROM identity.users WHERE normalized_username={name} OR normalized_email={name} OR mobile_number={mobile} FOR UPDATE").IgnoreQueryFilters().SingleOrDefaultAsync(ct);
            var valid=passwords.Verify(proof.Password??"",user?.PasswordHash??DummyPasswordHash);
            if(user is null || user.Disabled || user.IsServiceAccount || user.LockedUntil>Now || !valid || user.TwoFactorEnabled && !await SecondFactorAsync(user,proof.Code,ct))
            {
                grant.Attempts++;
                if(user is {Disabled:false} && !(user.LockedUntil>Now)) {user.FailedAttempts++; if(user.FailedAttempts>=5){user.LockedUntil=Now.AddMinutes(15);user.FailedAttempts=0;}}
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); throw new IdentityFailure(401,"Invalid workspace credentials or second factor.");
            }
            if(await db.ExternalLogins.AnyAsync(x=>x.UserId==user.Id && x.Provider==grant.Provider,ct)) throw new IdentityFailure(409,"A different identity from this provider is already linked to your account.");
            db.ExternalLogins.Add(new(){Provider=grant.Provider,Subject=grant.Subject,UserId=user.Id}); factorVerified=user.TwoFactorEnabled;
        }
        else user=await LockedUserAsync(link.UserId,ct);
        if(user is null || user.Disabled || user.IsServiceAccount || user.LockedUntil>Now) throw new IdentityFailure(401,"Account is unavailable.");
        user.FailedAttempts=0; user.LockedUntil=null; db.ExternalGrants.Remove(grant);
        LoginResult result;
        if(user.TwoFactorEnabled && !factorVerified)
        {
            var challenge=TokenIssuer.RandomToken(); db.MfaChallenges.Add(new(){TokenHash=TokenIssuer.HashToken(challenge),UserId=user.Id,TenantId=user.TenantId,ExpiresAt=Now.AddMinutes(5)});
            result=new(null,null,challenge);
        }
        else result=await SessionAsync(user,factorVerified,Guid.NewGuid(),Now.AddDays(30),ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return result;
    }
}




