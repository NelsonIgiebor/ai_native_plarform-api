namespace SorteFederation.Builders.Endpoints.Connectors;

public sealed class ConnectorCredentialsEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapConnectorCredentialsEndpoints(endpoints);

public static IEndpointRouteBuilder MapConnectorCredentialsEndpoints(IEndpointRouteBuilder e)
    {
        e.MapPost("/connector-credentials", async (CreateCredentialRequest r, ClaimsPrincipal user, PlatformRuntimeService s, CancellationToken t) =>
        {
            var credential = await s.AddCredential(r, user, t);
            return Results.Ok(new { credential.Id, credential.ConnectorId, credential.Scheme, credential.Active, credential.CreatedAt, credential.UpdatedAt });
        }).RequireAuthorization().WithTags("Connector Credentials");

        e.MapPost("/connector-credentials/{credentialId:guid}/revoke", async (Guid credentialId, Guid tenantId, ClaimsPrincipal user, PlatformRuntimeService s, CancellationToken t)=>await s.RevokeCredential(tenantId,credentialId,user,t)?Results.NoContent():Results.NotFound()).RequireAuthorization().WithTags("Connector Credentials");

        return e;
    }
}
