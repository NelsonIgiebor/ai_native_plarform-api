namespace SorteFederation.Identity.Api;

public sealed record LoginRequest(string Username, string Password, string? CaptchaToken = null);
public sealed record MfaLoginRequest(string ChallengeToken, string Code);
public sealed record TenantProvisionRequest(string TenantName, string Username, string Email, string DisplayName, string Password, string? MobileNumber = null, string? CaptchaToken = null);
public sealed record UserCreateRequest(string Username, string Email, string DisplayName, string Password, string? MobileNumber = null, string? CaptchaToken = null);
public sealed record UserUpdateRequest(string DisplayName, string? MobileNumber = null);
public sealed record PasswordProof(string Password);
public sealed record MfaProof(string Password, string Code);
public sealed record CodeRequest(string Code);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record NameRequest(string Name);
public sealed record IdsRequest(Guid[] Ids);
public sealed record PermissionsRequest(string[] Permissions);
public sealed record RoleRequest(string Name, string[] Permissions);
public sealed record CreateIntegrationRequest(string Name, string[] Permissions, DateTimeOffset ExpiresAt);
public sealed record UserSummary(Guid Id, string Username, string Email, string DisplayName, bool Disabled, bool TwoFactorEnabled, string? MobileNumber = null);
public sealed record AccessTokenResponse(string AccessToken, int ExpiresIn = 600, string TokenType = "Bearer");
public sealed record TwoFactorChallengeResponse(bool RequiresTwoFactor, string ChallengeToken, int ExpiresIn = 300);
public sealed record LoginResult(AccessTokenResponse? Tokens, string? RefreshToken, string? ChallengeToken)
{
    public bool RequiresTwoFactor => ChallengeToken is not null;
}
public sealed class IdentityFailure(int status, string title) : Exception(title)
{
    public int Status { get; } = status;
}


