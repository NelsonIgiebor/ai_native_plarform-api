using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using UppaFederation.Assistant;
using UppaFederation.Builders.Services.AI;

namespace UppaFederation.Builders.Services;

/// <summary>Creates a model client governed by the signed-in tenant's AI policy and usage limits.</summary>
public sealed class PolicyAwareAgentChatClientFactory(
    TenantAiPolicyService policies,
    AiUsageMeter usage,
    ISecretResolver secrets,
    IHttpClientFactory httpClients,
    IConfiguration configuration,
    [FromKeyedServices("chat")] IChatClient localChat,
    ILogger<PolicyAwareAgentChatClientFactory> logger)
{
    /// <summary>
    /// Creates a chat client configured by the tenant AI policy for the requested feature.
    /// </summary>
    /// <remarks>Platform-managed provider requests reserve and record AI usage for the tenant.</remarks>
    /// <param name="context">The assistant request context containing tenant, user, principal, and application information.</param>
    /// <param name="feature">The feature requesting access to the AI provider.</param>
    /// <param name="token">The cancellation token for the asynchronous operation.</param>
    /// <returns>A task that represents the asynchronous operation and contains the configured chat client.</returns>
    /// <exception cref="AiRequestPolicyException">AI access is disabled or the configured provider mode is not supported.</exception>
    /// <exception cref="InvalidOperationException">The configured cloud provider is missing a valid HTTPS endpoint, model, public network address, or API key.</exception>
    public async Task<IChatClient> CreateAsync(AssistantRequestContext context, string feature, CancellationToken token)
    {
        var policy = await policies.ResolveAsync(context.TenantId, feature, token, context.UserId);
        if (BuilderRoleNames.IsSystemAdmin(context.Principal) && policy.Mode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
            policy = policy with { Mode = "Local", Provider = "ollama", Endpoint = null,
                Model = configuration["AI:Local:Model"] ?? "qwen3:8b", ApiKeyReference = null, ApiKey = null };
        if (policy.Mode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
            throw new AiRequestPolicyException("AI is disabled for this tenant.");

        IChatClient provider;
        if (policy.Mode.Equals("Local", StringComparison.OrdinalIgnoreCase))
        {
            provider = localChat;
        }
        else if (policy.Mode.Equals("CustomerCloud", StringComparison.OrdinalIgnoreCase) ||
                 policy.Mode.Equals("PlatformManaged", StringComparison.OrdinalIgnoreCase))
        {
            var endpoint = policy.Endpoint;
            var model = policy.Model;
            var secretReference = policy.ApiKeyReference;
            var secretValue = policy.ApiKey;
            var authScheme = policy.AuthScheme;
            if (policy.Mode.Equals("PlatformManaged", StringComparison.OrdinalIgnoreCase))
            {
                endpoint ??= configuration["AI:Endpoint"];
                model ??= configuration["AI:Model"];
                secretReference ??= configuration["AI:ApiKeyReference"];
                authScheme = configuration["AI:AuthScheme"] ?? authScheme;
            }
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(model))
                throw new InvalidOperationException("The configured cloud AI provider needs an HTTPS endpoint and a model.");
            if (!await PublicOutboundSockets.HasPublicAddressAsync(uri.DnsSafeHost, token))
                throw new InvalidOperationException("The AI endpoint must resolve to a public network address.");

            var key = secretValue ?? (string.IsNullOrWhiteSpace(secretReference) ? null : secrets.Resolve(secretReference));
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("The configured cloud AI provider has no API key.");

            var credential = new ApiKeyCredential(key);
            var authentication = authScheme.Equals("api-key", StringComparison.OrdinalIgnoreCase)
                ? ApiKeyAuthenticationPolicy.CreateHeaderApiKeyPolicy(credential, "X-API-Key", "")
                : ApiKeyAuthenticationPolicy.CreateBearerAuthorizationPolicy(credential);
            var options = new OpenAIClientOptions
            {
                Endpoint = uri,
                Transport = new HttpClientPipelineTransport(httpClients.CreateClient("builders-ai-outbound"))
            };
#pragma warning disable OPENAI001 // The custom AuthenticationPolicy overload is required for tenant-specific auth headers.
            provider = new ChatClient(model, authentication, options).AsIChatClient();
#pragma warning restore OPENAI001
        }
        else
        {
            throw new AiRequestPolicyException("The configured AI provider mode is not supported for agent tools.");
        }

        return new ChatClientBuilder(provider)
            .Use(async (messages, options, inner, cancellationToken) =>
            {
                var requestMessages = messages.ToArray();
                var requestOptions = options?.Clone() ?? new ChatOptions();
                requestOptions.ModelId = policy.Model ?? configuration["AI:Local:Model"] ?? "qwen3:8b";
                requestOptions.MaxOutputTokens = requestOptions.MaxOutputTokens is int requestedLimit
                    ? Math.Clamp(requestedLimit, 1, policy.MaxOutputTokens)
                    : policy.MaxOutputTokens;

                var inputText = string.Join("\n", requestMessages.Select(message => message.Text));
                var estimatedInput = AiUsageMeter.EstimateTokens(inputText);
                AiUsageReservation? reservation = policy.Mode.Equals("PlatformManaged", StringComparison.OrdinalIgnoreCase)
                    ? await usage.ReserveAsync(policy, estimatedInput, cancellationToken)
                    : null;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var response = await inner.GetResponseAsync(requestMessages, requestOptions, cancellationToken);
                    timer.Stop();
                    var inputTokens = response.Usage?.InputTokenCount ?? estimatedInput;
                    var outputTokens = response.Usage?.OutputTokenCount ?? AiUsageMeter.EstimateTokens(response.Text ?? "");
                    await usage.RecordAsync(policy, reservation, context.ApplicationId, feature,
                        policy.Provider, requestOptions.ModelId ?? policy.Model ?? "unknown", inputTokens, outputTokens,
                        response.Usage is null, "completed", null, timer.ElapsedMilliseconds, cancellationToken);
                    return response;
                }
                catch (Exception exception)
                {
                    timer.Stop();
                    try
                    {
                        await usage.RecordAsync(policy, reservation, context.ApplicationId, feature, policy.Provider,
                            requestOptions.ModelId ?? policy.Model ?? "unknown", estimatedInput, 0, true, "failed",
                            exception.GetType().Name, timer.ElapsedMilliseconds, CancellationToken.None);
                    }
                    catch (Exception auditException)
                    {
                        logger.LogError(auditException, "Could not record agent model usage for tenant {TenantId}.", context.TenantId);
                    }
                    throw;
                }
            }, null)
            .Build();
    }
}
