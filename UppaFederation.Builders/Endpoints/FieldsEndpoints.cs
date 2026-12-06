using UppaFederation.Builders.Contracts;
using UppaFederation.Builders.Services;

namespace UppaFederation.Builders.Endpoints;

public sealed class FieldsEndpoints : UppaFederation.Shared.EndPoints.IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapFieldsEndpoints(endpoints);

public static IEndpointRouteBuilder MapFieldsEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/fields", (CreateFieldRequest request, BuilderMetadataService service, CancellationToken token) => service.CreateField(request, token))
            .RequireAuthorization().WithName("CreateBuilderField").WithTags("Fields");
        return endpoints;
    }
}
