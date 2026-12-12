
using Microsoft.Extensions.Options;
using UppaFederation.Licensing;

namespace UppaFederation.Builders.Licensing;

public sealed class BuilderLicenseService(
    IOptions<BuilderLicensingOptions> options,
    BuilderServerFingerprint fingerprint,
    IHostEnvironment environment,
    IConfiguration configuration,
    ILogger<BuilderLicenseService> logger)
{
    private readonly BuilderLicensingOptions _options = options.Value;
    private readonly string _deploymentMode = configuration[$"{BuilderDeploymentModes.SectionName}:Mode"] ?? BuilderDeploymentModes.Hosted;
    private readonly object _gate = new();
    private DateTimeOffset? _firstRunUtc;
    private BuilderProductLicenseStatus? _cachedStatus;
    private DateTimeOffset _cachedUntilUtc;

    /// <summary>
    /// Gets the current Builder product license status.
    /// </summary>
    /// <remarks>For on-premise deployments, the status is cached for 15 seconds.</remarks>
    /// <returns>The current Builder product license status.</returns>
    public BuilderProductLicenseStatus GetStatus()
    {
        if (!string.Equals(_deploymentMode, BuilderDeploymentModes.OnPremise, StringComparison.OrdinalIgnoreCase))
            return new(false, true, "not-applicable", "Builder licensing applies only to on-premise deployments.", "", null, null, null, null, []);

        if (!_options.Enabled)
            return new(false, true, "disabled", "On-premise licensing enforcement is disabled.", "", null, null, null, null, []);

        lock (_gate)
        {
            if (_cachedStatus is not null && DateTimeOffset.UtcNow < _cachedUntilUtc)
                return _cachedStatus;
            _cachedStatus = EvaluateStatus();
            _cachedUntilUtc = DateTimeOffset.UtcNow.AddSeconds(15);
            return _cachedStatus;
        }
    }

    /// <summary>
    /// Evaluates the current builder license status.
    /// </summary>
    /// <returns>A status describing whether the license is valid and whether the builder is permitted to run.</returns>
    private BuilderProductLicenseStatus EvaluateStatus()
    {
        var currentFingerprint = fingerprint.GetFingerprint();

        if (string.IsNullOrWhiteSpace(_options.PublicKeyPem))
            return Denied("configuration-error", "Licensing is enabled but the verification public key is not configured.", currentFingerprint);

        var path = Path.IsPathRooted(_options.LicenseFilePath)
            ? _options.LicenseFilePath
            : Path.Combine(environment.ContentRootPath, _options.LicenseFilePath);
        if (!File.Exists(path)) return EvaluateGrace(currentFingerprint);

        try
        {
            var envelope = JsonSerializer.Deserialize<LicenseEnvelope>(File.ReadAllText(path), JsonOptions);
            var verification = LicenseSignatureVerifier.Verify(envelope, _options.PublicKeyPem);
            if (!verification.IsValid || verification.License is null)
                return Denied("invalid-license", verification.Error ?? "The license could not be verified.", currentFingerprint);

            var license = verification.License;
            if (!string.Equals(license.BoundFingerprint, currentFingerprint, StringComparison.OrdinalIgnoreCase))
                return Denied("fingerprint-mismatch", "This license is activated for a different server installation.", currentFingerprint, license);

            var now = DateTimeOffset.UtcNow;
            if (license.IssuedUtc > now.AddMinutes(5))
                return Denied("not-yet-valid", "The license issue date is in the future.", currentFingerprint, license);
            if (license.ExpiresUtc <= now)
                return Denied("expired", "The license has expired.", currentFingerprint, license);

            return new(true, true, "valid", "The license is valid.", currentFingerprint,
                license.LicenseId, license.CustomerId, license.ExpiresUtc, license.LicensedServerCount,
                license.Features ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogError(ex, "Builder license could not be read or verified.");
            return Denied("invalid-license", "The license could not be read or verified. Check the license file and public key configuration.", currentFingerprint);
        }
    }

    /// <summary>
    /// Evaluates whether the activation grace period permits operation.
    /// </summary>
    /// <remarks>Calculates the remaining grace period from the first-run timestamp and configured grace
    /// period.</remarks>
    /// <param name="currentFingerprint">Identifies the current installation fingerprint.</param>
    /// <returns>A license status indicating grace-period access or denial after the grace period expires.</returns>
    private BuilderProductLicenseStatus EvaluateGrace(string currentFingerprint)
    {
        var elapsedDays = (DateTimeOffset.UtcNow - GetFirstRunUtc()).TotalDays;
        var remaining = Math.Max(0, _options.GracePeriodDays - elapsedDays);
        if (remaining > 0)
            return new(true, true, "activation-grace", $"No license is installed. Activation grace period: {Math.Ceiling(remaining)} day(s) remaining.",
                currentFingerprint, null, null, null, null, []);
        return Denied("license-required", "The activation grace period has ended. Install a valid Uppa license to continue.", currentFingerprint);
    }

    /// <summary>
    /// Gets the UTC time at which the licensing grace period first ran.
    /// </summary>
    /// <remarks>Returns the cached first-run time when available. Persists the initial time to the
    /// installation identifier's first-run file and logs persistence failures.</remarks>
    /// <returns>The persisted or newly initialized first-run time in UTC.</returns>
    private DateTimeOffset GetFirstRunUtc()
    {
        lock (_gate)
        {
            if (_firstRunUtc.HasValue) return _firstRunUtc.Value;
            var path = Path.IsPathRooted(_options.InstallationIdPath)
                ? _options.InstallationIdPath + ".first-run"
                : Path.Combine(environment.ContentRootPath, _options.InstallationIdPath + ".first-run");
            try
            {
                if (File.Exists(path) && DateTimeOffset.TryParse(File.ReadAllText(path), out var stored))
                    return (_firstRunUtc = stored.ToUniversalTime()).Value;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var now = DateTimeOffset.UtcNow;
                File.WriteAllText(path, now.ToString("O"));
                return (_firstRunUtc = now).Value;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "Could not persist licensing grace-period start time.");
                return (_firstRunUtc = DateTimeOffset.UtcNow).Value;
            }
        }
    }

    /// <summary>
    /// Creates a denied license status.
    /// </summary>
    /// <remarks>The denied status is valid when license enforcement is disabled.</remarks>
    /// <param name="state">The license denial state.</param>
    /// <param name="message">The reason the license was denied.</param>
    /// <param name="fingerprintValue">The server fingerprint used for license validation.</param>
    /// <param name="license">The license payload, or null when no payload is available.</param>
    /// <returns>A denied license status containing the applicable license details.</returns>
    private BuilderProductLicenseStatus Denied(string state, string message, string fingerprintValue, LicensePayload? license = null) =>
        new(true, !_options.Enforce, state, message, fingerprintValue, license?.LicenseId, license?.CustomerId,
            license?.ExpiresUtc, license?.LicensedServerCount, license?.Features ?? []);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
