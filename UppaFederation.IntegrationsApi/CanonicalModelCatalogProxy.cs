using UppaFederation.Integrations.Contracts;

namespace UppaFederation.IntegrationsApi;

/// <summary>
/// Proxies requests for the active canonical model catalog.
/// </summary>
/// <remarks>Requires an authorization header in the current HTTP request.</remarks>
/// <param name="clients">The factory used to create the builder tenant integrations HTTP client.</param>
/// <param name="accessor">The accessor used to read the current HTTP request context.</param>
public sealed class CanonicalModelCatalogProxy(IHttpClientFactory clients, IHttpContextAccessor accessor)
{
    /// <summary>
    /// Retrieves the active canonical model document from the tenant configuration catalog.
    /// </summary>
    /// <param name="token">The cancellation token used to cancel the request.</param>
    /// <returns>The active canonical model document.</returns>
    /// <exception cref="UnauthorizedAccessException">The request lacks an authorization header or the upstream service rejects the authorization.</exception>
    /// <exception cref="HttpRequestException">The active catalog is unavailable or the response content is empty.</exception>
    public async Task<CanonicalModelDocumentV1> GetActiveAsync(CancellationToken token)
    {
        var authorization = accessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(authorization)) throw new UnauthorizedAccessException();

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/tenant-configurations/canonical-models");
        request.Headers.TryAddWithoutValidation("Authorization", authorization);

        using var response = await clients.CreateClient("builder-tenant-integrations")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new UnauthorizedAccessException();

        if (!response.IsSuccessStatusCode) throw new HttpRequestException("The active canonical model catalog is unavailable.");

        return await response.Content.ReadFromJsonAsync<CanonicalModelDocumentV1>(cancellationToken: token)
            ?? throw new HttpRequestException("The active canonical model catalog response was empty.");
    }
}
