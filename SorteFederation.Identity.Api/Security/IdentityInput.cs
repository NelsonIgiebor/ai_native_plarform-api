 
namespace SorteFederation.Identity.Api.Security;

public static partial class IdentityInput
{
    public static string Normalize(string value) => value.Trim().ToUpperInvariant();
    public static string? Mobile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Length > 40) throw new IdentityFailure(400,"Use an international mobile number including country code, for example +905321234567.");
        var normalized = string.Concat(value.Trim().Where(c => c is not (' ' or '-' or '(' or ')')));
        if (normalized.StartsWith("00",StringComparison.Ordinal)) normalized = "+" + normalized[2..];
        if (!Regex.IsMatch(normalized,@"^\+[1-9][0-9]{7,14}$",RegexOptions.CultureInvariant)) throw new IdentityFailure(400,"Use an international mobile number including country code, for example +905321234567.");
        return normalized;
    }
    public static string LoginMobile(string value)
    {
        try { return Mobile(value) ?? ""; } catch (IdentityFailure) { return ""; }
    }
    public static void Account(string? username, string? email, string? displayName, string? password)
    {
        if (username is null || !UsernamePattern().IsMatch(username) || email is null || email.Length > 254 ||
            !new EmailAddressAttribute().IsValid(email) || !NameValid(displayName) || !PasswordValid(password))
            throw new IdentityFailure(400, "Provide a valid username, email, display name and a password of 16–128 characters.");
    }
    public static bool NameValid(string? name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 200;
    public static bool PasswordValid(string? password) => password is { Length: >= 16 and <= 128 };
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9._-]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();
}

