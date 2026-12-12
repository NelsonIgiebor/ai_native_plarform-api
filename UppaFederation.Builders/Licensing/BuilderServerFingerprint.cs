
namespace UppaFederation.Builders.Licensing;

public sealed class BuilderServerFingerprint(IConfiguration configuration, IHostEnvironment environment)
{
    /// <summary>
    /// Generates a stable fingerprint for the current builder server installation.
    /// </summary>
    /// <remarks>The product UUID and machine ID are read from the first available platform
    /// location.</remarks>
    /// <returns>A hashed fingerprint that combines the installation ID, available hardware and machine identifiers, and machine
    /// name.</returns>
    public string GetFingerprint()
    {
        var installationId = GetOrCreateInstallationId();
        var productUuid = ReadFirstAvailable(
            "/sys/class/dmi/id/product_uuid",
            "/sys/devices/virtual/dmi/id/product_uuid");
        var machineId = ReadFirstAvailable("/etc/machine-id", "/var/lib/dbus/machine-id");

        var material = string.Join('\n',
            "uppa-builder-fingerprint-v1",
            Normalize(productUuid),
            Normalize(machineId),
            installationId,
            Normalize(Environment.MachineName));

        return Hash(material);
    }

    /// <summary>
    /// Gets the persisted Builder installation ID or creates and persists a new one.
    /// </summary>
    /// <remarks>Uses the Licensing:InstallationIdPath configuration value when set; otherwise, uses
    /// license/installation-id beneath the content root.</remarks>
    /// <returns>A 32-character GUID string in lowercase hexadecimal format without separators.</returns>
    /// <exception cref="InvalidOperationException">The installation ID could not be persisted because the configured location is unavailable or unwritable.</exception>
    private string GetOrCreateInstallationId()
    {
        var configuredPath = configuration["Licensing:InstallationIdPath"] ?? "license/installation-id";
        var path = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(environment.ContentRootPath, configuredPath);

        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path).Trim() : "";
            if (Guid.TryParse(existing, out var parsed)) return parsed.ToString("N");

            var installationId = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, Encoding.UTF8);
            writer.Write(installationId);
            writer.Flush();
            return installationId;
        }
        catch (IOException)
        {
            // Concurrent startup may have created the installation id.
            try
            {
                var existing = File.ReadAllText(path).Trim();
                if (Guid.TryParse(existing, out var parsed)) return parsed.ToString("N");
            }
            catch { }
            throw new InvalidOperationException("Could not persist the Builder installation ID. Configure Licensing:InstallationIdPath to a writable persistent location.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Builder cannot write its installation ID. Configure Licensing:InstallationIdPath to a writable persistent location.");
        }
    }

    /// <summary>
    /// Reads the first available nonempty, meaningful text value from the specified paths.
    /// </summary>
    /// <param name="paths">The file paths to inspect in order.</param>
    /// <returns>The trimmed contents of the first valid file found, or "unavailable" when no valid value is available.</returns>
    private static string ReadFirstAvailable(params string[] paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (!File.Exists(path)) continue;
                var value = File.ReadAllText(path).Trim();
                if (!string.IsNullOrWhiteSpace(value) && !value.All(c => c == '0' || c == '-' || c == '{' || c == '}'))
                    return value;
            }
            catch { }
        }
        return "unavailable";
    }

    private static string Normalize(string value) => value.Trim().ToLowerInvariant();

    /// <summary>
    /// Computes a SHA-256 hash for the specified value.
    /// </summary>
    /// <param name="value">The string to hash.</param>
    /// <returns>The lowercase hexadecimal representation of the SHA-256 hash.</returns>
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
