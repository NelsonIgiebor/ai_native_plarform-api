namespace UppaFederation.Builders.Services.AI;

public sealed record AiGatewayResponse(string Provider, string? Content, IReadOnlyList<object> Sources);

/// <summary>
/// Provides tenant-aware AI gateway operations for knowledge retrieval, policy evaluation, inference, and audit
/// recording.
/// </summary>
/// <param name="knowledge">The knowledge service used to retrieve tenant knowledge sources.</param>
/// <param name="policies">The service used to resolve AI policies for a tenant.</param>
/// <param name="inference">The service used to perform AI inference requests.</param>
/// <param name="audit">The service used to record AI gateway audit events.</param>
/// <param name="accessor">The HTTP context accessor used to associate requests with audit events.</param>
public sealed class AiGatewayService(
    KnowledgeService knowledge,
    TenantAiPolicyService policies,
    AiInferenceService inference,
    AuditService audit,
    IHttpContextAccessor accessor)
{
    /// <summary>
    /// Completes a knowledge-chat request using tenant knowledge and the configured inference policy.
    /// </summary>
    /// <param name="request">The tenant, prompt, and optional knowledge query.</param>
    /// <param name="token">A cancellation token that cancels the operation.</param>
    /// <returns>A gateway response containing the provider, generated content, and matching knowledge sources.</returns>
    /// <exception cref="ArgumentException">Thrown when the tenant identifier or prompt is missing, or the prompt or knowledge query exceeds the supported
    /// size limit.</exception>
    public async Task<AiGatewayResponse> CompleteAsync(AiPromptRequest request, CancellationToken token)
    {
        if (request.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(request.Prompt))
            throw new ArgumentException("Tenant and prompt are required.");
        if (request.Prompt.Length > 32_000 || request.KnowledgeQuery?.Length > 2_000)
            throw new ArgumentException("Prompt or knowledge query exceeds the supported size limit.");

        var documents = request.KnowledgeQuery is null
            ? [] : await knowledge.SearchAsync(new KnowledgeSearchRequest(request.TenantId, request.KnowledgeQuery), token);
        var sources = documents.Select(x => (object)new { x.Id, x.Title, x.Source }).ToList();
        var policy = await policies.ResolveAsync(request.TenantId, "knowledge-chat", token);
        if (policy.Mode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
        {
            await RecordAudit(request.TenantId, "disabled", sources.Count, "disabled", token);
            return new AiGatewayResponse("disabled", null, sources);
        }

        var context = string.Join("\n\n", documents.Select(x => $"[{x.Title}]\n{x.Content}"));
        if (context.Length > 120_000) context = context[..120_000];
        var prompt = string.IsNullOrWhiteSpace(context)
            ? request.Prompt : $"Knowledge sources:\n{context}\n\nRequest:\n{request.Prompt}";
        var result = await inference.CompleteAsync(request.TenantId, null, "knowledge-chat",
            "Answer using the supplied tenant knowledge sources when relevant. Do not invent facts.", prompt,
            null, false, token);
        await RecordAudit(request.TenantId, result.Provider, sources.Count, "completed", token);
        return new AiGatewayResponse(result.Provider, result.Content, sources);
    }

    /// <summary>
    /// Records an AI request completion audit event.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant associated with the audit event.</param>
    /// <param name="provider">The AI provider used for the request.</param>
    /// <param name="sourceCount">The number of sources used by the request.</param>
    /// <param name="outcome">The outcome of the AI request.</param>
    /// <param name="token">The cancellation token for the operation.</param>
    /// <returns>A task that represents the asynchronous audit operation.</returns>
    private Task RecordAudit(Guid tenantId, string provider, int sourceCount, string outcome, CancellationToken token) =>
        audit.Record(new CreateAuditEventRequest(tenantId, "ai.request.completed", "ai", null,
            JsonSerializer.Serialize(new { provider, sourceCount, outcome })),
            accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal(), accessor.HttpContext?.TraceIdentifier, token);
}
