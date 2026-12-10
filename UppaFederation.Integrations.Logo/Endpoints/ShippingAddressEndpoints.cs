using UppaFederation.Integrations.Logo.Requests.ShippingAddress;
using UppaFederation.Integrations.Logo.Services;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class ShippingAddressEndpoints
{
    public static IEndpointRouteBuilder MapShippingAddressEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/shipping-addresses").WithTags("Shipping addresses");

        // GET /api/shipping-addresses?customerCode=&customerId=&code=&name=&skip=&take=
        g.MapGet("/", async (Query<GetShippingAddressLogoRequest> query, ShippingAddressLogoService svc) =>
            ToResult(await svc.GetShippingAddresesAsync(query.Value)));

        g.MapPost("/", async (AddShippingAddressLogoRequest request, ShippingAddressLogoService svc) =>
            ToResult(await svc.AddShippingAddressAsync(request)));

        // PUT /api/shipping-addresses/{id}  (id in the route wins over any Id in the body)
        g.MapPut("/{id:long}", async (long id, UpdateShippingAddressLogoRequest request, ShippingAddressLogoService svc) =>
        {
            request.Id = id;
            return ToResult(await svc.UpdateShippingAddressAsync(request));
        });

        return app;
    }
}
