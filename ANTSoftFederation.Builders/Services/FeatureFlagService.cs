using SorteFederation.Builders.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace SorteFederation.Builders.Services;

public sealed class FeatureFlagService(BuilderDbContext db)
{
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
