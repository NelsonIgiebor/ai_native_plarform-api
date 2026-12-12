using System.Security.Cryptography;
using UppaFederation.Licensing;

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    PrintUsage();
    return 0;
}

try
{
    var values = ParseArgs(args);
    var privateKeyPem = Environment.GetEnvironmentVariable("UPPA_LICENSE_PRIVATE_KEY_PEM");

    if (string.IsNullOrWhiteSpace(privateKeyPem) && values.TryGetValue("key-file", out var keyPath))
        privateKeyPem = await File.ReadAllTextAsync(keyPath);

    if (string.IsNullOrWhiteSpace(privateKeyPem))
        throw new ArgumentException("Provide the private key through UPPA_LICENSE_PRIVATE_KEY_PEM or --key-file.");

    var licenseId = Required(values, "license-id");
    var customerId = Required(values, "customer-id");
    var fingerprint = Required(values, "fingerprint").ToLowerInvariant();

    var expires = DateTimeOffset.Parse(Required(values, "expires-utc"), System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal);

    var serverCount = int.Parse(values.GetValueOrDefault("servers", "1"), System.Globalization.CultureInfo.InvariantCulture);

    if (serverCount != 1)
        throw new ArgumentException("Offline licenses are currently bound to one server fingerprint. Shared multi-server seat enforcement requires the vendor activation service.");

    var features = values.GetValueOrDefault("features", "builder").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    var output = Required(values, "output");
    var overwrite = values.ContainsKey("overwrite");

    var payload = new LicensePayload(
        licenseId,
        customerId,
        fingerprint,
        DateTimeOffset.UtcNow,
        expires,
        serverCount,
        features);

    await LicenseFileIssuer.WriteLicenseFileAsync(output, payload, privateKeyPem, overwrite);
    Console.WriteLine($"License file created: {Path.GetFullPath(output)}");
    Console.WriteLine($"License ID: {licenseId}");
    Console.WriteLine($"Customer ID: {customerId}");
    Console.WriteLine($"Expires UTC: {expires:O}");
    Console.WriteLine("Private key was not written to the license file.");
    return 0;
}
catch (Exception ex) when (ex is ArgumentException or FormatException or IOException or UnauthorizedAccessException or CryptographicException)
{
    Console.Error.WriteLine($"License issuance failed: {ex.Message}");
    PrintUsage();
    return 1;
}

static Dictionary<string, string> ParseArgs(string[] arguments)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < arguments.Length; i++)
    {
        if (!arguments[i].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Unexpected argument: {arguments[i]}");
        var key = arguments[i][2..];
        if (key.Equals("overwrite", StringComparison.OrdinalIgnoreCase))
        {
            values[key] = "true";
            continue;
        }
        if (++i >= arguments.Length || arguments[i].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Missing value for --{key}.");
        values[key] = arguments[i];
    }
    return values;
}

static string Required(IReadOnlyDictionary<string, string> values, string key) =>
    values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
        ? value
        : throw new ArgumentException($"Missing required option --{key}.");

static void PrintUsage()
{
    Console.WriteLine("UppaFederation.LicenseIssuer --license-id <id> --customer-id <tenant-id> --fingerprint <64-char-sha256> --expires-utc <ISO-8601> --output <file> [--servers <count>] [--features <csv>] [--key-file <pem-file>] [--overwrite]");
    Console.WriteLine("Set UPPA_LICENSE_PRIVATE_KEY_PEM or use --key-file. Keep the vendor private key outside customer deployments.");
}
