using UppaFederation.Integrations.Logo.Requests.Product;
using UppaFederation.Integrations.Logo.Services;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/products").WithTags("Products");

        // GET /api/products?stockCode=&name=&skip=&take=
        g.MapGet("/", async (Query<GetProductLogoRequest> query, ProductLogoService svc) =>
            ToResult(await svc.GetProductsAsync(query.Value)));

        // GET /api/products/{id}
        g.MapGet("/{id:long}", async (long id, ProductLogoService svc) =>
            ToResult(await svc.GetProductAsync(new GetProductLogoRequest { Id = id })));

        return app;
    }
}
