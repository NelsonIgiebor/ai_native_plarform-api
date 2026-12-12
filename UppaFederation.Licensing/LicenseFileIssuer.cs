using System.Security.Cryptography;
using System.Text.Json;

namespace UppaFederation.Licensing;

/// <summary>Creates signed license envelopes. Use only in a vendor-controlled issuer process.</summary>
public static class LicenseFileIssuer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static LicenseEnvelope CreateSignedEnvelope(LicensePayload payload, string privateKeyPem)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPem);
        if (string.IsNullOrWhiteSpace(payload.LicenseId)) throw new ArgumentException("LicenseId is required.", nameof(payload));
        if (string.IsNullOrWhiteSpace(payload.CustomerId)) throw new ArgumentException("CustomerId is required.", nameof(payload));
        if (payload.BoundFingerprint.Length != 64 || !payload.BoundFingerprint.All(Uri.IsHexDigit))
            throw new ArgumentException("BoundFingerprint must be a 64-character SHA-256 hex fingerprint.", nameof(payload));
        if (payload.LicensedServerCount < 1) throw new ArgumentOutOfRangeException(nameof(payload), "LicensedServerCount must be at least 1.");
        if (payload.ExpiresUtc <= payload.IssuedUtc) throw new ArgumentException("ExpiresUtc must be later than IssuedUtc.", nameof(payload));

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var signature = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return new(Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signature));
    }

    public static async Task WriteLicenseFileAsync(
        string outputPath,
        LicensePayload payload,
        string privateKeyPem,
        bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var envelope = CreateSignedEnvelope(payload, privateKeyPem);
        var fullPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var mode = overwrite ? FileMode.Create : FileMode.CreateNew;
        await using var stream = new FileStream(fullPath, mode, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        await JsonSerializer.SerializeAsync(stream, envelope, JsonOptions, cancellationToken);
        await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
    }
}
