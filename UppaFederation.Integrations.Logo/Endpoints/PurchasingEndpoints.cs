using UppaFederation.Integrations.Logo.Requests.Base;
using UppaFederation.Integrations.Logo.Requests.Purchasing;
using UppaFederation.Integrations.Logo.Services.Purchasing;
using static UppaFederation.Integrations.Logo.Endpoints.EndpointHelpers;

namespace UppaFederation.Integrations.Logo.Endpoints;

/// <summary>
/// Purchase side (contract 1.1). Every read accepts firmNumber and periodNumber; empty means the adapter's defaults.
/// Lists accept skip/take (take defaults to 100, at most 1000) and return Total, FilteredTotal and ServerTime.
/// </summary>
public static class PurchasingEndpoints
{
    public static IEndpointRouteBuilder MapPurchasingEndpoints(this IEndpointRouteBuilder app)
    {
        // GET /api/info  (adapter name, contract version, firms)
        app.MapGet("/info", (OrganizationLogoService svc) => ToResult(svc.GetInfo())).WithTags("Adapter");

        // ---- Organization ----
        // GET /api/companies
        app.MapGet("/companies", async (OrganizationLogoService svc) =>
            ToResult(await svc.GetCompaniesAsync())).WithTags("Organization");

        // GET /api/warehouses?firmNumber=
        app.MapGet("/warehouses", async (Query<BaseLogoRequest> query, OrganizationLogoService svc) =>
            ToResult(await svc.GetWarehousesAsync(query.Value))).WithTags("Organization");

        // GET /api/units?code=&name=&skip=&take=&firmNumber=
        app.MapGet("/units", async (Query<GetUnitSetLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetUnitSetsAsync(query.Value))).WithTags("Master data");

        // ---- Master data ----
        var suppliers = app.MapGroup("/suppliers").WithTags("Master data");
        // GET /api/suppliers?code=&title=&taxNumber=&modifiedSince=&includeInactive=&skip=&take=&firmNumber=
        suppliers.MapGet("/", async (Query<GetSupplierLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetSuppliersAsync(query.Value)));
        suppliers.MapGet("/{id:int}", async (int id, Query<GetSupplierLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetSupplierAsync(id, query.Value)));

        var materials = app.MapGroup("/materials").WithTags("Master data");
        // GET /api/materials?code=&name=&groupCode=&cardType=&modifiedSince=&includeInactive=&skip=&take=&firmNumber=
        materials.MapGet("/", async (Query<GetMaterialLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetMaterialsAsync(query.Value)));
        materials.MapGet("/{id:int}", async (int id, Query<GetMaterialLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetMaterialAsync(id, query.Value)));

        var services = app.MapGroup("/services").WithTags("Master data");
        // GET /api/services?code=&name=&cardType=&modifiedSince=&includeInactive=&skip=&take=&firmNumber=
        services.MapGet("/", async (Query<GetServiceCardLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetServicesAsync(query.Value)));
        services.MapGet("/{id:int}", async (int id, Query<GetServiceCardLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetServiceAsync(id, query.Value)));

        // GET /api/stock-balances?materialId=&materialCode=&warehouseNumber=&includeZero=&skip=&take=&firmNumber=&periodNumber=
        app.MapGet("/stock-balances", async (Query<GetStockBalanceLogoRequest> query, MasterDataLogoService svc) =>
            ToResult(await svc.GetStockBalancesAsync(query.Value))).WithTags("Master data");

        // ---- Purchase orders ----
        var orders = app.MapGroup("/purchase-orders").WithTags("Purchase orders");
        // GET /api/purchase-orders?number=&platformReference=&documentNumber=&supplierCode=&supplierId=&status=&dateFrom=&dateTo=
        //     &openOnly=&includeCancelled=&includeLines=&modifiedSince=&skip=&take=&firmNumber=&periodNumber=
        orders.MapGet("/", async (Query<GetPurchaseOrderLogoRequest> query, PurchaseOrderLogoService svc) =>
            ToResult(await svc.GetOrdersAsync(query.Value)));
        // GET /api/purchase-orders/{id}?firmNumber=&periodNumber=  (always with lines)
        orders.MapGet("/{id:int}", async (int id, Query<GetPurchaseOrderLogoRequest> query, PurchaseOrderLogoService svc) =>
            ToResult(await svc.GetOrderAsync(id, query.Value)));
        // POST /api/purchase-orders  (idempotent per PlatformReference)
        orders.MapPost("/", async (AddPurchaseOrderLogoRequest request, PurchaseOrderLogoService svc) =>
            ToResult(await svc.CreateOrderAsync(request)));

        // ---- Purchase invoices ----
        var invoices = app.MapGroup("/purchase-invoices").WithTags("Purchase invoices");
        // GET /api/purchase-invoices?number=&documentNumber=&supplierCode=&supplierId=&type=&dateFrom=&dateTo=&orderId=
        //     &includeCancelled=&includeLines=&modifiedSince=&skip=&take=&firmNumber=&periodNumber=
        invoices.MapGet("/", async (Query<GetPurchaseInvoiceLogoRequest> query, PurchaseInvoiceLogoService svc) =>
            ToResult(await svc.GetInvoicesAsync(query.Value)));
        // GET /api/purchase-invoices/{id}?firmNumber=&periodNumber=  (always with lines)
        invoices.MapGet("/{id:int}", async (int id, Query<GetPurchaseInvoiceLogoRequest> query, PurchaseInvoiceLogoService svc) =>
            ToResult(await svc.GetInvoiceAsync(id, query.Value)));

        return app;
    }
}
