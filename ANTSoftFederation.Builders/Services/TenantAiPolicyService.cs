using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Services;

public sealed record ResolvedAiPolicy(
    Guid TenantId,
    string Mode,
    string Provider,
    string? Endpoint,
    string? Model,
    string? ApiKeyReference,
    string? ApiKey,
    string AuthScheme,
    long MonthlyTokenLimit,
    int MonthlyRequestLimit,
    int MaxOutputTokens);

public sealed class TenantAiPolicyService(BuilderDbContext db, IConfiguration configuration)
{
    public async Task<ResolvedAiPolicy> ResolveAsync(Guid tenantId, string feature, CancellationToken token, string? userId = null)
    {
        var designerFeature = IsDesignerFeature(feature);
        var localModel = configuration["AI:Local:Model"] ?? "qwen3:8b";
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var userModel = await db.AiUserModels.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x =>
                x.TenantId == tenantId && x.UserId == userId && x.RecordState == RecordState.Active, token);
            if (userModel is not null)
            {
                var limits = await db.AiTenantPolicies.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId, token);
                return new ResolvedAiPolicy(tenantId, "CustomerCloud", userModel.Provider, userModel.Endpoint,
                    userModel.Model, null, userModel.ApiKey,
                    userModel.AuthScheme, limits?.MonthlyTokenLimit ?? 100_000,
                    limits?.MonthlyRequestLimit ?? 1_000, limits?.MaxOutputTokens ?? 4_096);
            }
        }
        var stored = await db.AiTenantPolicies.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenantId, token);
        if (stored is not null)
        {
            // Local Ollama is the built-in generation option for every tenant.
            // Persisted tenant policies configure optional hosted providers; they
            // must not remove access to the platform's local generation features.
            if (designerFeature && stored.Mode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                return new ResolvedAiPolicy(tenantId, "Local", "ollama", null, localModel, null, null,
                    "bearer", stored.MonthlyTokenLimit, stored.MonthlyRequestLimit,
                    Math.Clamp(stored.MaxOutputTokens, 1, 32_000));
            var platformManaged = stored.Mode.Equals("PlatformManaged", StringComparison.OrdinalIgnoreCase);
            var local = stored.Mode.Equals("Local", StringComparison.OrdinalIgnoreCase);
            return new ResolvedAiPolicy(tenantId, stored.Mode,
                local ? "ollama" : string.IsNullOrWhiteSpace(stored.Provider) && platformManaged ? configuration["AI:Provider"] ?? "openai-compatible" : stored.Provider,
                stored.Endpoint ?? (platformManaged ? configuration["AI:Endpoint"] : null),
                stored.Model ?? (platformManaged ? configuration["AI:Model"] : local ? localModel : null),
                stored.ApiKeyReference ?? (platformManaged ? configuration["AI:ApiKeyReference"] : null),
                stored.PersonalApiKey,
                platformManaged ? configuration["AI:AuthScheme"] ?? stored.AuthScheme : stored.AuthScheme,
                stored.MonthlyTokenLimit, stored.MonthlyRequestLimit, stored.MaxOutputTokens);
        }

        // Local Ollama is the built-in AI path for every feature and tenant.
        // A missing provider (or the legacy "disabled" default) must not hide AI
        // from features outside the original designer allowlist. Tenants can still
        // explicitly choose Disabled in their saved policy where that is supported.
        var globalProvider = configuration["AI:Provider"] ?? "local";
        var mode = globalProvider.Equals("disabled", StringComparison.OrdinalIgnoreCase) ||
                   globalProvider.Equals("local", StringComparison.OrdinalIgnoreCase) ||
                   globalProvider.Equals("ollama", StringComparison.OrdinalIgnoreCase)
            ? "Local"
            : "PlatformManaged";
        var resolvedProvider = mode.Equals("Local", StringComparison.OrdinalIgnoreCase) ? "ollama" : globalProvider;
        var resolvedModel = mode.Equals("Local", StringComparison.OrdinalIgnoreCase)
            ? configuration["AI:Local:Model"] ?? "qwen3:8b"
            : configuration["AI:Model"];
        return new ResolvedAiPolicy(tenantId, mode, resolvedProvider,
            configuration["AI:Endpoint"], resolvedModel, configuration["AI:ApiKeyReference"],
            null,
            configuration["AI:AuthScheme"] ?? "bearer", 100_000, 1_000, 4_096);
    }

    private static bool IsDesignerFeature(string feature) =>
        feature.Equals("page-designer", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("application-scaffold", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("workflow-generation", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("workflow-edit-proposal", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("workflow-test-scenarios", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("workflow-explanation", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("rule-generation", StringComparison.OrdinalIgnoreCase) ||
        feature.Equals("dashboard-generation", StringComparison.OrdinalIgnoreCase);

    public async Task<ResolvedAiPolicy> GetAsync(Guid tenantId, CancellationToken token) =>
        await ResolveAsync(tenantId, "platform", token);

    public async Task<ResolvedAiPolicy> SaveAsync(UpdateTenantAiPolicyRequest request, CancellationToken token)
    {
        if (request.TenantId == Guid.Empty) throw new ArgumentException("A tenant is required.");
        if (!new[] { "Disabled", "Local", "CustomerCloud", "PlatformManaged" }.Contains(request.Mode, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("AI mode must be Disabled, Local, CustomerCloud, or PlatformManaged.");
        if (request.MonthlyTokenLimit < 0 || request.MonthlyRequestLimit < 0 || request.MaxOutputTokens is < 1 or > 32_000)
            throw new ArgumentException("AI usage limits are outside the supported range.");
        if (request.Mode.Equals("CustomerCloud", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(request.Model))
                throw new ArgumentException("Cloud AI requires an HTTPS endpoint and model name.");
            if (string.IsNullOrWhiteSpace(request.ApiKeyReference) && string.IsNullOrWhiteSpace(request.ApiKey) &&
                string.IsNullOrWhiteSpace((await db.AiTenantPolicies.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == request.TenantId, token))?.PersonalApiKey))
                throw new ArgumentException("Customer-managed cloud AI requires a secure API-key reference.");
        }
        if (request.Mode.Equals("PlatformManaged", StringComparison.OrdinalIgnoreCase) &&
            (!Uri.TryCreate(request.Endpoint ?? configuration["AI:Endpoint"], UriKind.Absolute, out var platformUri) ||
             platformUri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(request.Model ?? configuration["AI:Model"])))
            throw new ArgumentException("Platform-managed AI must have a configured HTTPS endpoint and model.");

        var policy = await db.AiTenantPolicies.SingleOrDefaultAsync(x => x.TenantId == request.TenantId, token);
        if (policy is null)
        {
            policy = new BuilderAiTenantPolicy { TenantId = request.TenantId };
            db.AiTenantPolicies.Add(policy);
        }
        if (!string.IsNullOrWhiteSpace(request.ApiKey) && !string.IsNullOrWhiteSpace(policy.ApiKeyReference))
            throw new ArgumentException("A secure API-key reference is already managed for this tenant. Ask an administrator to change the AI policy.");
        policy.Mode = request.Mode;
        policy.Provider = request.Provider?.Trim() ?? "";
        policy.Endpoint = request.Endpoint?.Trim();
        policy.Model = request.Model?.Trim();
        if (!string.IsNullOrWhiteSpace(request.ApiKey)) policy.PersonalApiKey = request.ApiKey.Trim();
        else if (!request.KeepExistingApiKey) policy.PersonalApiKey = null;
        if (!string.IsNullOrWhiteSpace(request.ApiKeyReference)) policy.ApiKeyReference = request.ApiKeyReference.Trim();
        policy.AuthScheme = request.AuthScheme?.Trim().ToLowerInvariant() is "api-key" ? "api-key" : "bearer";
        policy.MonthlyTokenLimit = request.MonthlyTokenLimit;
        policy.MonthlyRequestLimit = request.MonthlyRequestLimit;
        policy.MaxOutputTokens = request.MaxOutputTokens;
        policy.UpdatedAt = DateTimeOffset.UtcNow;
        policy.Version++;
        await db.SaveChangesAsync(token);
        return new ResolvedAiPolicy(policy.TenantId, policy.Mode, policy.Provider, policy.Endpoint, policy.Model,
            policy.ApiKeyReference, policy.PersonalApiKey, policy.AuthScheme, policy.MonthlyTokenLimit, policy.MonthlyRequestLimit, policy.MaxOutputTokens);
    }
}

public sealed record UpdateTenantAiPolicyRequest(
    Guid TenantId,
    string Mode,
    string? Provider,
    string? Endpoint,
    string? Model,
    string? ApiKeyReference,
    string? AuthScheme,
    long MonthlyTokenLimit,
    int MonthlyRequestLimit,
    int MaxOutputTokens,
    string? ApiKey = null,
    bool KeepExistingApiKey = true);
