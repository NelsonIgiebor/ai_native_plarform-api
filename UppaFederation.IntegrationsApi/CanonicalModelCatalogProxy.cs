using UppaFederation.Integrations.Contracts;

namespace UppaFederation.IntegrationsApi;

public sealed class CanonicalModelCatalogProxy(IHttpClientFactory clients, IHttpContextAccessor accessor)
{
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
