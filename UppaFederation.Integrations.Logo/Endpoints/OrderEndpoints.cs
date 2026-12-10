using UppaFederation.Integrations.Logo.Requests.Order;
using UppaFederation.Integrations.Logo.Services;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/orders").WithTags("Orders");

        g.MapPost("/", async (AddOrderLogoRequest request, OrderLogoService svc) =>
            ToResult(await svc.AddOrderAsync(request)));

        g.MapGet("/{id:long}", async (long id, OrderLogoService svc) =>
            ToResult(await svc.GetOrderAsync(new GetOrderLogoRequest { Id = id })));

        return app;
    }
}
