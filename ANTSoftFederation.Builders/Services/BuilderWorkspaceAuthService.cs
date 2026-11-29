using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Domain;
using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace SorteFederation.Builders.Services;

public sealed class BuilderWorkspaceAuthService(
    BuilderDbContext db,
    IPasswordHasher<BuilderApplicationUser> hasher,
    IConfiguration configuration)
{
    public async Task<object> SignUpIndividual(IndividualWorkspaceSignupRequest request, CancellationToken token)
    {
        var displayName = (request.FullName ?? string.Empty).Trim();
        var email = (request.Email ?? string.Empty).Trim();
        var normalizedEmail = email.ToUpperInvariant();
        if (displayName.Length is < 2 or > 200)
            throw new ArgumentException("Enter your name (2–200 characters).", nameof(request));
        if (email.Length is < 5 or > 320 || !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Enter a valid email address.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length is < 16 or > 128)
            throw new ArgumentException("Your password must contain between 16 and 128 characters.", nameof(request));
        if (!request.TermsAccepted)
            throw new ArgumentException("Accept the terms to create an individual account.", nameof(request));
        if (await db.ApplicationUsers.IgnoreQueryFilters().AnyAsync(x => x.NormalizedEmail == normalizedEmail, token))
            throw new InvalidOperationException("An account with this email address already exists. Sign in or contact your organization administrator.");

        var strategy = db.Database.CreateExecutionStrategy();
        BuilderWorkspaceAccess? workspaceAccess = null;
        BuilderApplicationUser? account = null;
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var tenant = new Tenant
            {
                TenantId = Guid.CreateVersion7(),
                Name = $"{displayName}'s workspace",
                RecordState = RecordState.Active,
                HasActiveSubscription = false,
                SubscriptionMaxApplications = 1,
                SubscriptionMaxUsers = 1
            };
            account = new BuilderApplicationUser
            {
                TenantId = tenant.TenantId,
                Email = email,
                NormalizedEmail = normalizedEmail,
                DisplayName = displayName,
                PasswordHash = string.Empty,
                IsActive = true,
                MustChangePassword = false
            };
            account.PasswordHash = hasher.HashPassword(account, request.Password);
            workspaceAccess = new BuilderWorkspaceAccess
            {
                TenantId = tenant.TenantId,
                UserId = account.Id,
                Role = "BuilderAdmin",
                IsActive = true
            };

            db.Tenants.Add(tenant);
            db.ApplicationUsers.Add(account);
            db.WorkspaceAccess.Add(workspaceAccess);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        });

        return CreateSession(workspaceAccess!, account!);
    }

    public async Task<object?> Login(BuilderWorkspaceLoginRequest request, CancellationToken token)
    {
        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length is < 3 or > 320 || string.IsNullOrWhiteSpace(request.Password)) return null;
        var normalized = email.ToUpperInvariant();
        var candidates = await db.WorkspaceAccess.IgnoreQueryFilters().AsNoTracking()
            .Where(x => db.Tenants.IgnoreQueryFilters().Any(tenant => tenant.TenantId == x.TenantId && tenant.RecordState == RecordState.Active) &&
                x.IsActive && x.RecordState == RecordState.Active && x.User.IsActive &&
                x.User.RecordState == RecordState.Active && x.User.NormalizedEmail == normalized)
            .Select(x => new { Access = x, User = x.User })
            .ToListAsync(token);
        var match = candidates.FirstOrDefault(x => hasher.VerifyHashedPassword(x.User, x.User.PasswordHash, request.Password) != PasswordVerificationResult.Failed);
        if (match is null) return null;

        return CreateSession(match.Access, match.User);
    }

    public async Task<object?> Refresh(ClaimsPrincipal principal, CancellationToken token)
    {
        if (!Guid.TryParse(principal.FindFirstValue("builder_workspace_access_id"), out var accessId) ||
            !Guid.TryParse(principal.FindFirstValue("tenant_id"), out var tenantId) ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub"), out var userId)) return null;

        var access = await db.WorkspaceAccess.IgnoreQueryFilters().Include(x => x.User).SingleOrDefaultAsync(x =>
            db.Tenants.IgnoreQueryFilters().Any(tenant => tenant.TenantId == x.TenantId && tenant.RecordState == RecordState.Active) &&
            x.Id == accessId && x.TenantId == tenantId && x.UserId == userId && x.IsActive &&
            x.RecordState == RecordState.Active && x.User.IsActive && x.User.RecordState == RecordState.Active, token);
        return access is null ? null : CreateSession(access, access.User);
    }

    private object CreateSession(BuilderWorkspaceAccess access, BuilderApplicationUser user)
    {
        var signingKey = configuration["Auth:Jwt:Key"] ?? throw new InvalidOperationException("Auth:Jwt:Key is required to issue Builder workspace tokens.");
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Email),
            new Claim("tenant_id", user.TenantId.ToString()),
            new Claim("builder_workspace_user", "true"),
            new Claim("builder_workspace_access_id", access.Id.ToString()),
            new Claim("builder_workspace_security_version", access.SecurityVersion.ToString()),
            new Claim("builder_workspace_role", access.Role)
        };
        claims.Add(new Claim(ClaimTypes.Role, access.Role is "BuilderAdmin" or "BuilderEditor" ? BuilderRoleNames.Developer : "BuilderViewer"));

        var expires = DateTimeOffset.UtcNow.AddMinutes(45);
        var issuer = configuration["Auth:BuilderWorkspace:Issuer"] ?? "sorte.builder.workspace";
        var audience = configuration["Auth:BuilderWorkspace:Audience"] ?? "antsoft.builder.workspace";
        var jwt = new JwtSecurityToken(issuer, audience, claims, expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256));
        return new
        {
            accessToken = new JwtSecurityTokenHandler().WriteToken(jwt), expiresAt = expires,
            userId = user.Id.ToString(), email = user.Email, displayName = user.DisplayName,
            userRoles = access.Role is "BuilderAdmin" or "BuilderEditor"
                ? new[] { access.Role, BuilderRoleNames.Developer } : new[] { access.Role },
            permissions = Array.Empty<string>(),
            user = new { id = user.Id.ToString(), companyId = user.TenantId.ToString(), userName = user.DisplayName, role = access.Role, permissions = Array.Empty<string>() },
            mustChangePassword = user.MustChangePassword, authMode = "builderWorkspace"
        };
    }

    public async Task<bool> ChangePassword(ClaimsPrincipal principal, ChangeBuilderAppUserPasswordRequest request, CancellationToken token)
    {
        if (!Guid.TryParse(principal.FindFirstValue("tenant_id"), out var tenantId) ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub"), out var userId)) return false;
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8 || request.NewPassword.Length > 100 ||
            request.NewPassword != request.ConfirmPassword) throw new ArgumentException("New password must be at least 8 characters and match the confirmation.");
        var user = await db.ApplicationUsers.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == userId && x.TenantId == tenantId &&
            x.IsActive && x.RecordState == RecordState.Active, token);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed) return false;
        user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
        user.MustChangePassword = false;
        user.SecurityVersion++;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        return true;
    }
}
