namespace UppaFederation.Licensing;

/// <summary>Signed license claims issued by Uppa's licensing authority.</summary>
public sealed record LicensePayload(
    string LicenseId,
    string CustomerId,
    string BoundFingerprint,
    DateTimeOffset IssuedUtc,
    DateTimeOffset ExpiresUtc,
    int LicensedServerCount,
    string[] Features);

/// <summary>Base64 UTF-8 JSON payload and RSA/SHA-256 signature.</summary>
public sealed record LicenseEnvelope(string Payload, string Signature);

public sealed record BuilderProductLicenseStatus(
    bool LicensingEnabled,
    bool Allowed,
    string State,
    string Message,
    string Fingerprint,
    string? LicenseId,
    string? CustomerId,
    DateTimeOffset? ExpiresUtc,
    int? LicensedServerCount,
    IReadOnlyList<string> Features);

public sealed record LicenseVerificationResult(bool IsValid, LicensePayload? License, string? Error);
