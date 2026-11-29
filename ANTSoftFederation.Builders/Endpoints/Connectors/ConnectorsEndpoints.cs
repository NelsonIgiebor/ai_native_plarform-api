namespace SorteFederation.Builders.Endpoints.Connectors;

public sealed class ConnectorsEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapConnectorsEndpoints(endpoints);

public static IEndpointRouteBuilder MapConnectorsEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/applications/{applicationId:guid}/connectors", (Guid applicationId, Guid tenantId,
            ClaimsPrincipal user, BuilderMetadataService service, CancellationToken token) => service.ListConnectors(applicationId, tenantId, user, token))
            .RequireAuthorization().WithTags("Connectors");
        endpoints.MapPost("/connectors", (CreateConnectorRequest request, ClaimsPrincipal user,
            BuilderMetadataService service, CancellationToken token) => service.CreateConnector(request, user, token))
            .RequireAuthorization().WithTags("Connectors");
        endpoints.MapPut("/connectors/{connectorId:guid}", (Guid connectorId, UpdateConnectorRequest request,
            ClaimsPrincipal user, BuilderMetadataService service, CancellationToken token) => service.UpdateConnector(connectorId, request, user, token))
            .RequireAuthorization().WithTags("Connectors");
        return endpoints;
    }
}
