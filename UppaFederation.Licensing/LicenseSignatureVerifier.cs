using System.Security.Cryptography;
using System.Text.Json;

namespace UppaFederation.Licensing;

/// <summary>
/// Verifies license envelopes against a PEM-encoded RSA public key.
/// </summary>
/// <remarks>Validates the envelope, signature, and license payload using SHA-256 and PKCS#1 v1.5
/// padding.</remarks>
public static class LicenseSignatureVerifier
{
    /// <summary>
    /// Configures JSON serialization and deserialization with web defaults.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Verifies a license envelope by validating its payload and signature with the configured public key.
    /// </summary>
    /// <param name="envelope">The license envelope to verify.</param>
    /// <param name="publicKeyPem">The PEM-encoded RSA public key used to verify the license signature.</param>
    /// <returns>The verification result, including the parsed license payload when verification succeeds.</returns>
    public static LicenseVerificationResult Verify(LicenseEnvelope? envelope, string publicKeyPem)
    {
        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Payload) || string.IsNullOrWhiteSpace(envelope.Signature))
            return Invalid("The license file is empty or malformed.");
        if (string.IsNullOrWhiteSpace(publicKeyPem))
            return Invalid("The verification public key is not configured.");

        try
        {
            var payloadBytes = Convert.FromBase64String(envelope.Payload);
            var signature = Convert.FromBase64String(envelope.Signature);
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);
            if (!rsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return Invalid("The license signature could not be verified.");

            var payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, JsonOptions);
            if (payload is null || string.IsNullOrWhiteSpace(payload.LicenseId) ||
                string.IsNullOrWhiteSpace(payload.CustomerId) || string.IsNullOrWhiteSpace(payload.BoundFingerprint) ||
                payload.LicensedServerCount < 1 || payload.ExpiresUtc <= payload.IssuedUtc)
                return Invalid("The signed license payload is incomplete or invalid.");

            return new(true, payload, null);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException or ArgumentException)
        {
            return Invalid("The license payload or signature is invalid.");
        }
    }

    /// <summary>
    /// Creates a license verification result indicating failure.
    /// </summary>
    /// <param name="error">The error that describes why license verification failed.</param>
    /// <returns>A failed license verification result containing the error.</returns>
    private static LicenseVerificationResult Invalid(string error) => new(false, null, error);
}
