namespace UppaFederation.Portal.EndPoints;


/// <summary>
/// Registers the application claims API endpoints.
/// </summary>
public sealed class ApplicationClaimsEndPoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder group) => EntityEndpointBuilder.MapCrud(group, typeof(ApplicationClaim), "/application-claims", "ApplicationClaim");
}

