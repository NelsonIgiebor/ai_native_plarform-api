using UppaFederation.Integrations.Logo.Requests.Payment;
using UppaFederation.Integrations.Logo.Services;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        // Bank fiches
        var bank = app.MapGroup("/bank-fiches").WithTags("Payments");
        bank.MapPost("/", async (AddBankFicheLogoRequest request, PaymentLogoService svc) =>
            ToResult(await svc.AddBankFicheAsync(request)));
        bank.MapGet("/{id:long}", async (long id, PaymentLogoService svc) =>
            ToResult(await svc.GetBankFicheAsync(new GetBankFicheLogoRequest { Id = id })));

        // Current (customer account) fiches
        var current = app.MapGroup("/current-fiches").WithTags("Payments");
        current.MapPost("/", async (AddCurrentFicheLogoRequest request, PaymentLogoService svc) =>
            ToResult(await svc.AddCurrentFicheAsync(request)));
        current.MapGet("/{id:long}", async (long id, PaymentLogoService svc) =>
            ToResult(await svc.GetCurrentFicheAsync(new GetCurrentFicheLogoRequest { Id = id })));

        return app;
    }
}
