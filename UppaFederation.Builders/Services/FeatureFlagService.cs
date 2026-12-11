
namespace UppaFederation.Builders.Services;

/// <summary>
/// Provides feature flag validation and evaluation for tenant applications.
/// </summary>
/// <param name="db">The database context used to retrieve feature flag definitions.</param>
public sealed class FeatureFlagService(BuilderDbContext db)
{
    /// <summary>
    /// Validates a feature flag key and optional rules JSON.
    /// </summary>
    /// <remarks>The key must start with a letter and contain no more than 80 letters, digits, dots,
    /// underscores, or hyphens. Rules JSON cannot exceed 8 KB and must contain non-empty string claim and value
    /// properties.</remarks>
    /// <param name="key">The feature flag key.</param>
    /// <param name="rulesJson">The JSON rules for the feature flag.</param>
    /// <exception cref="ArgumentException">Thrown when the key or rules JSON is invalid.</exception>
    public static void ValidateDefinition(string key, string? rulesJson)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 80 ||
            !System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z][A-Za-z0-9._-]{0,79}$"))
            throw new ArgumentException("Feature flag keys must start with a letter and contain no more than 80 letters, numbers, dots, underscores, or hyphens.");
        if (string.IsNullOrWhiteSpace(rulesJson)) return;
        if (System.Text.Encoding.UTF8.GetByteCount(rulesJson) > 8_192)
            throw new ArgumentException("Feature flag rules cannot exceed 8 KB.");

        using var document = System.Text.Json.JsonDocument.Parse(rulesJson);
        var root = document.RootElement;
        if (root.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !root.TryGetProperty("claim", out var claim) || claim.ValueKind != System.Text.Json.JsonValueKind.String ||
            string.IsNullOrWhiteSpace(claim.GetString()) || claim.GetString()!.Length > 200 ||
            !root.TryGetProperty("value", out var value) || value.ValueKind != System.Text.Json.JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()) || value.GetString()!.Length > 500)
            throw new ArgumentException("Feature flag rules must be a JSON object with non-empty string 'claim' and 'value' properties.");
    }

    /// <summary>
    /// Determines whether a feature flag is enabled for the specified tenant and application.
    /// </summary>
    /// <remarks>Feature flags without rules are enabled for the identified tenant and application. System
    /// administrators bypass feature flag rules.</remarks>
    /// <param name="tenantId">The tenant identifier associated with the feature flag.</param>
    /// <param name="applicationId">The application identifier associated with the feature flag.</param>
    /// <param name="key">The feature flag key.</param>
    /// <param name="user">The claims principal used to evaluate feature flag rules.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>true if the feature flag is enabled and satisfies its rules or the user is a system administrator; otherwise,
    /// false.</returns>
    public async Task<bool> IsEnabledAsync(Guid tenantId, Guid applicationId, string key, ClaimsPrincipal user, CancellationToken token)
    {
        if (BuilderRoleNames.IsSystemAdmin(user)) return true;
        var flag = await db.FeatureFlags.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId && x.ApplicationId == applicationId && x.Key == key, token);
        if (flag is null || !flag.Enabled) return false;
        if (string.IsNullOrWhiteSpace(flag.RulesJson)) return true;
        try
        {
            ValidateDefinition(flag.Key, flag.RulesJson);
            using var rules = System.Text.Json.JsonDocument.Parse(flag.RulesJson);
            var claim = rules.RootElement.GetProperty("claim").GetString()!;
            var value = rules.RootElement.GetProperty("value").GetString()!;
            return user.Claims.Any(x => x.Type.Equals(claim, StringComparison.OrdinalIgnoreCase) &&
                x.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
        }
        catch (ArgumentException) { return false; }
        catch (System.Text.Json.JsonException) { return false; }
    }
}
