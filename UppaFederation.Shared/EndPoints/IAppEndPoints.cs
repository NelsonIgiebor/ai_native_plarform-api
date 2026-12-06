using Microsoft.AspNetCore.Routing;

namespace UppaFederation.Shared.EndPoints;

public interface IAppEndPoints
{
    void MapEndpoint(IEndpointRouteBuilder app);
}
