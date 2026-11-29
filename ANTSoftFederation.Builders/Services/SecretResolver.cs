namespace SorteFederation.Builders.Services;

public interface ISecretResolver
{
    string Resolve(string reference);
    string ResolveForTenant(Guid tenantId, string reference);
}

public sealed class EnvironmentSecretResolver(IConfiguration configuration) : ISecretResolver
{
    public string Resolve(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) throw new InvalidOperationException("A connector secret reference is required.");
        var value = configuration[$"Secrets:{reference}"] ?? Environment.GetEnvironmentVariable(reference);
        return !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Secret '{reference}' was not found.");
    }

    public string ResolveForTenant(Guid tenantId, string reference)
    {
        ValidateTenantReference(tenantId, reference);
        var tenantKey = tenantId.ToString("N");
        var value = configuration[$"Secrets:Tenants:{tenantKey}:{reference}"] ??
            Environment.GetEnvironmentVariable(TenantEnvironmentName(tenantKey, reference));
        return !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException("Tenant integration secret was not found in the configured secret provider.");
    }

    internal static void ValidateTenantReference(Guid tenantId, string reference)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(reference) || reference.Length > 128 ||
            !System.Text.RegularExpressions.Regex.IsMatch(reference, "^[A-Za-z0-9][A-Za-z0-9_.-]*$"))
            throw new InvalidOperationException("Tenant integration secret reference is invalid.");
    }

    internal static string TenantEnvironmentName(string tenantKey, string reference) =>
        $"ANTSOFT_TENANT_{tenantKey}_{reference}".ToUpperInvariant();
}

public sealed class VaultOrEnvironmentSecretResolver(IConfiguration configuration, IHttpClientFactory clients) : ISecretResolver
{
    public string Resolve(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) throw new InvalidOperationException("A connector secret reference is required.");
        var address = configuration["Vault:Address"];
        var token = configuration["Vault:Token"] ?? Environment.GetEnvironmentVariable("VAULT_TOKEN");
        if (!string.IsNullOrWhiteSpace(address) && !string.IsNullOrWhiteSpace(token))
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps && !baseUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Vault:Address must use HTTPS except for localhost development.");
            var path = configuration[$"Vault:References:{reference}"] ?? reference;
            var uri = new Uri(baseUri, $"v1/{path.TrimStart('/')}");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-Vault-Token", token);
            using var response = clients.CreateClient("builders-connectors").Send(request);
            if (response.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                if (json.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("data", out var values) && values.TryGetProperty("value", out var secret))
                    return secret.GetString() ?? throw new InvalidOperationException($"Vault secret '{reference}' is empty.");
            }
        }
        var fallback = configuration[$"Secrets:{reference}"] ?? Environment.GetEnvironmentVariable(reference);
        return !string.IsNullOrWhiteSpace(fallback) ? fallback : throw new InvalidOperationException($"Secret '{reference}' was not found.");
    }

    public string ResolveForTenant(Guid tenantId, string reference)
    {
        EnvironmentSecretResolver.ValidateTenantReference(tenantId, reference);
        var tenantKey = tenantId.ToString("N");
        var address = configuration["Vault:Address"];
        var token = configuration["Vault:Token"] ?? Environment.GetEnvironmentVariable("VAULT_TOKEN");
        if (!string.IsNullOrWhiteSpace(address) && !string.IsNullOrWhiteSpace(token))
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var baseUri) ||
                baseUri.Scheme != Uri.UriSchemeHttps && !baseUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Vault:Address must use HTTPS except for localhost development.");
            var path = configuration[$"Vault:TenantReferences:{tenantKey}:{reference}"] ?? $"tenants/{tenantKey}/{reference}";
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, $"v1/{path.TrimStart('/')}"));
            request.Headers.Add("X-Vault-Token", token);
            using var response = clients.CreateClient("builders-connectors").Send(request);
            if (response.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                if (json.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("data", out var values) &&
                    values.TryGetProperty("value", out var secret) && !string.IsNullOrWhiteSpace(secret.GetString()))
                    return secret.GetString()!;
            }
        }
        var fallback = configuration[$"Secrets:Tenants:{tenantKey}:{reference}"] ??
            Environment.GetEnvironmentVariable(EnvironmentSecretResolver.TenantEnvironmentName(tenantKey, reference));
        return !string.IsNullOrWhiteSpace(fallback) ? fallback : throw new InvalidOperationException("Tenant integration secret was not found in the configured secret provider.");
    }
}
