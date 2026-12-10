using UppaFederation.Integrations.Logo.Requests.Customer;
using UppaFederation.Integrations.Logo.Services;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/customers").WithTags("Customers");

        // GET /api/customers?code=&name=&surname=&taxNumber=&tckn=&taxOffice=&tittle=&skip=&take=
        g.MapGet("/", async (Query<GetCustomerLogoRequest> query, CustomerLogoService svc) =>
            ToResult(await svc.GetCustomersAsync(query.Value)));

        // GET /api/customers/{id}  (full record from the Logo REST API)
        g.MapGet("/{id:long}", async (long id, CustomerLogoService svc) =>
            ToResult(await svc.GetCustomerAsync(new GetCustomerLogoRequest { Id = id })));

        // POST /api/customers
        g.MapPost("/", async (AddCustomerLogoRequest request, CustomerLogoService svc) =>
            ToResult(await svc.AddCustomerAsync(request)));

        // GET /api/customers/{customerCode}/extract?skip=&take=
        g.MapGet("/{customerCode}/extract", async (string customerCode, int? skip, int? take, CustomerLogoService svc) =>
            ToResult(await svc.GetCurrentExtractAsnyc(new GetCustomerExtractLogoRequest
            {
                CustomerCode = customerCode,
                Skip = skip ?? 0,
                Take = take ?? 0
            })));

        return app;
    }
}
