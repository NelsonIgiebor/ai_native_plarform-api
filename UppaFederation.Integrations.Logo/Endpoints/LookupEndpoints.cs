using UppaFederation.Integrations.Logo.Requests.Brand;
using UppaFederation.Integrations.Logo.Requests.PriceCard;
using UppaFederation.Integrations.Logo.Services;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class LookupEndpoints
{
    public static IEndpointRouteBuilder MapLookupEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/brands", async (Query<GetBrandLogoRequest> query, BrandLogoService svc) =>
            ToResult(await svc.GetBrandsAsync(query.Value))).WithTags("Lookups");

        // GET /api/currencies?firmNumber=001  (today's exchange rates)
        app.MapGet("/currencies", async (string firmNumber, CurrencyLogoService svc) =>
            ToResult(await svc.GetCurrenciesAsync(firmNumber))).WithTags("Lookups");

        // GET /api/price-cards?productStockCode=ABC123
        app.MapGet("/price-cards", async (Query<GetPriceCardLogoRequest> query, PriceCardLogoService svc) =>
            ToResult(await svc.GetPriceCardsAsync(query.Value))).WithTags("Lookups");

        return app;
    }
}
