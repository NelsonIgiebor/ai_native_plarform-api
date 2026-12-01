
using System.Security.Cryptography;
using System.Text;

namespace SorteFederation.Shared.Services;

public interface ISecurityService
{
    string GetSha256Hash(string input);
    byte[] GetpasswordSalt();
    byte[] GetpasswordHash(byte[] storedSalt, string password);
    bool VerifyPasswordHash(string password, byte[] storedHash, byte[] storedSalt);
}

public class SecurityService : ISecurityService
{
    private const int Pbkdf2Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 64;
    public string GetSha256Hash(string input)
    {
        using var hashAlgorithm = new SHA256CryptoServiceProvider();
        var byteValue = Encoding.UTF8.GetBytes(input);
        var byteHash = hashAlgorithm.ComputeHash(byteValue);
        return Convert.ToBase64String(byteHash);
    }

    public byte[] GetpasswordSalt()
    {
        return RandomNumberGenerator.GetBytes(SaltSize);
    }

    public byte[] GetpasswordHash(byte[] storedSalt, string password)
    {
        ArgumentNullException.ThrowIfNull(storedSalt);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        return Rfc2898DeriveBytes.Pbkdf2(password, storedSalt, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashSize);
    }

    private static void CreatePasswordHash(string password, out byte[] passwordHash, out byte[] passwordSalt)
    {
        if (password == null) throw new ArgumentNullException("password");
        if (string.IsNullOrWhiteSpace(password)) throw new ArgumentException("Value cannot be empty or whitespace only string.", "password");

        using (var hmac = new HMACSHA512())
        {
            passwordSalt = hmac.Key;
            passwordHash = hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(password));
        }
    }

    public bool VerifyPasswordHash(string password, byte[] storedHash, byte[] storedSalt)
    {
        if (password == null) throw new ArgumentNullException("password");
        if (string.IsNullOrWhiteSpace(password)) throw new ArgumentException("Value cannot be empty or whitespace only string.", "password");
        ArgumentNullException.ThrowIfNull(storedHash);
        ArgumentNullException.ThrowIfNull(storedSalt);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        byte[] computedHash;
        if (storedSalt.Length == SaltSize && storedHash.Length == HashSize)
        {
            computedHash = Rfc2898DeriveBytes.Pbkdf2(password, storedSalt, Pbkdf2Iterations, HashAlgorithmName.SHA256, storedHash.Length);
        }
        else if (storedSalt.Length == 128 && storedHash.Length == 64)
        {
            // Compatibility path for legacy HMAC-SHA512 hashes. Successful logins
            // are rehashed by the authentication endpoint using the PBKDF2 format.
            using var hmac = new HMACSHA512(storedSalt);
            computedHash = hmac.ComputeHash(Encoding.UTF8.GetBytes(password));
        }
        else
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(computedHash, storedHash);
    }

}
