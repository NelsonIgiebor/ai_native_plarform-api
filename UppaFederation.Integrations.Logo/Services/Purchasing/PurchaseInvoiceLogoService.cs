using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Purchasing;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Purchasing;
using UppaFederation.Integrations.Logo.Responses.Token;

namespace UppaFederation.Integrations.Logo.Services.Purchasing;

/// <summary>Purchase-side invoices (INVOICE + STLINE), read with SQL.</summary>
public class PurchaseInvoiceLogoService : PurchasingLogoServiceBase
{
    private readonly LogoPurchasingOptions purchasing;

    public PurchaseInvoiceLogoService(ILogoSettingProvider logoSettingProvider, IOptions<LogoOptions> options, ILogger<PurchaseInvoiceLogoService> logger)
        : base(logoSettingProvider, logger)
    {
        purchasing = options.Value.Purchasing;
    }

    public Task<BaseLogoResponse<PurchaseInvoiceLogoResponse>> GetInvoicesAsync(GetPurchaseInvoiceLogoRequest request) =>
        ListAsync<DocumentHeaderRow, PurchaseInvoiceLogoResponse>(request, s =>
        {
            var query = InvoiceQuery(s);
            query.BaseFilters.Add($"F.TRCODE IN ({LogoSql.IntList(purchasing.InvoiceTypeCodes())})");
            if (!request.IncludeCancelled) query.BaseFilters.Add("F.CANCELLED = 0");
            LogoSql.AddLike(query.Filters, query.Parameters, "F.FICHENO", "Number", Trimmed(request.Number));
            LogoSql.AddEquals(query.Filters, query.Parameters, "F.DOCODE", "DocumentNumber", Trimmed(request.DocumentNumber));
            LogoSql.AddEquals(query.Filters, query.Parameters, "C.CODE", "SupplierCode", Trimmed(request.SupplierCode));
            LogoSql.AddEquals(query.Filters, query.Parameters, "F.CLIENTREF", "SupplierId", request.SupplierId);
            LogoSql.AddEquals(query.Filters, query.Parameters, "F.TRCODE", "Type", request.Type);
            LogoSql.AddDateRange(query.Filters, query.Parameters, "F.DATE_", request.DateFrom, request.DateTo);
            if (request.OrderId is { } orderId)
            {
                query.Filters.Add($"EXISTS (SELECT 1 FROM {LogoSql.PeriodTable(s, "STLINE")} AS SL WITH (NOLOCK) WHERE SL.INVOICEREF = F.LOGICALREF AND SL.ORDFICHEREF = @OrderId)");
                query.Parameters.Add("OrderId", orderId);
            }
            LogoSql.AddChangedSince(query.Filters, query.Parameters, "F", request.ModifiedSince);
            return query;
        }, MapInvoice, (connection, s, invoices) => EnrichAsync(connection, s, invoices, request.IncludeLines));

    public async Task<BaseLogoResponse<PurchaseInvoiceLogoResponse>> GetInvoiceAsync(int id, GetPurchaseInvoiceLogoRequest request)
    {
        ById(request);
        var list = await ListAsync<DocumentHeaderRow, PurchaseInvoiceLogoResponse>(request, s =>
        {
            var query = InvoiceQuery(s);
            query.BaseFilters.Add($"F.TRCODE IN ({LogoSql.IntList(purchasing.InvoiceTypeCodes())})");
            LogoSql.AddEquals(query.Filters, query.Parameters, "F.LOGICALREF", "Id", id);
            return query;
        }, MapInvoice, (connection, s, invoices) => EnrichAsync(connection, s, invoices, includeLines: true));
        return ToSingle(list, $"Purchase invoice {id} not found in period {request.PeriodNumber?.ToString() ?? "(configured)"}.");
    }

    private static ListQuery InvoiceQuery(GetTokenLogoResponse s) => new()
    {
        Select = $"SELECT F.*, C.CODE AS SupplierCode, C.DEFINITION_ AS SupplierTitle, {LogoSql.ChangedAt("F")} AS ChangedAt",
        From = $" FROM {LogoSql.PeriodTable(s, "INVOICE")} AS F WITH (NOLOCK) LEFT JOIN {LogoSql.Table(s, "CLCARD")} AS C WITH (NOLOCK) ON C.LOGICALREF = F.CLIENTREF",
        OrderBy = "F.LOGICALREF"
    };

    private static PurchaseInvoiceLogoResponse MapInvoice(DocumentHeaderRow r, GetTokenLogoResponse s) => new()
    {
        FirmNumber = s.FirmNumber,
        PeriodNumber = s.PeriodNumber,
        Id = r.LOGICALREF,
        Type = r.TRCODE,
        TypeName = LogoCodes.InvoiceTypeName(r.TRCODE),
        IsReturn = LogoCodes.IsReturnInvoice(r.TRCODE),
        Number = r.FICHENO,
        Date = LogoSql.WithPackedTime(r.DATE_, r.TIME_),
        DocumentNumber = r.DOCODE,
        SpecialCode = r.SPECODE,
        AuthCode = r.CYPHCODE,
        SupplierId = r.CLIENTREF,
        SupplierCode = r.SupplierCode,
        SupplierTitle = r.SupplierTitle,
        WarehouseNumber = r.SOURCEINDEX,
        DivisionNumber = r.BRANCH,
        DepartmentNumber = r.DEPARTMENT,
        IsCancelled = r.CANCELLED == 1,
        GrossTotal = r.GROSSTOTAL,
        DiscountTotal = r.TOTALDISCOUNTS,
        VatTotal = r.TOTALVAT,
        NetTotal = r.NETTOTAL,
        CurrencyType = r.TRCURR,
        ExchangeRate = r.TRRATE,
        Note = Join(r.GENEXP1, r.GENEXP2, r.GENEXP3, r.GENEXP4),
        UpdatedAt = r.ChangedAt
    };

    private static async Task EnrichAsync(SqlConnection connection, GetTokenLogoResponse s, List<PurchaseInvoiceLogoResponse> invoices, bool includeLines)
    {
        if (invoices.Count == 0) return;
        var ids = invoices.Select(i => i.Id).ToList();

        var links = await LogoSql.QueryByIdsAsync<InvoiceOrderLinkRow>(connection,
            $"SELECT DISTINCT L.INVOICEREF, L.ORDFICHEREF FROM {LogoSql.PeriodTable(s, "STLINE")} AS L WITH (NOLOCK) WHERE L.INVOICEREF IN @Ids AND L.ORDFICHEREF > 0",
            ids, s.CommandTimeoutSeconds);
        var ordersByInvoice = links.ToLookup(l => l.INVOICEREF, l => l.ORDFICHEREF);
        foreach (var invoice in invoices)
            invoice.OrderIds = ordersByInvoice[invoice.Id].Distinct().OrderBy(x => x).ToList();

        if (!includeLines) return;

        var lines = await LogoSql.QueryByIdsAsync<DocumentLineRow>(connection, $@"
            SELECT L.*,
                   COALESCE(I.CODE, SV.CODE) AS ItemCode,
                   COALESCE(I.NAME, SV.DEFINITION_) AS ItemName,
                   U.CODE AS UnitCode,
                   O.FICHENO AS OrderNumber
            FROM {LogoSql.PeriodTable(s, "STLINE")} AS L WITH (NOLOCK)
            LEFT JOIN {LogoSql.Table(s, "ITEMS")} AS I WITH (NOLOCK) ON L.LINETYPE IN ({LogoSql.IntList(LogoCodes.ItemLineTypes)}) AND I.LOGICALREF = L.STOCKREF
            LEFT JOIN {LogoSql.Table(s, "SRVCARD")} AS SV WITH (NOLOCK) ON L.LINETYPE = {LogoCodes.LineTypeService} AND SV.LOGICALREF = L.STOCKREF
            LEFT JOIN {LogoSql.Table(s, "UNITSETL")} AS U WITH (NOLOCK) ON U.LOGICALREF = L.UOMREF
            LEFT JOIN {LogoSql.PeriodTable(s, "ORFICHE")} AS O WITH (NOLOCK) ON O.LOGICALREF = L.ORDFICHEREF
            WHERE L.INVOICEREF IN @Ids
            ORDER BY L.INVOICEREF, L.LOGICALREF", ids, s.CommandTimeoutSeconds);

        var byInvoice = lines.ToLookup(l => l.INVOICEREF);
        foreach (var invoice in invoices)
            invoice.Lines = byInvoice[invoice.Id].Select(l => new PurchaseInvoiceLineLogoResponse
            {
                Id = l.LOGICALREF,
                InvoiceId = l.INVOICEREF,
                LineType = l.LINETYPE,
                LineTypeName = LogoCodes.LineTypeName(l.LINETYPE),
                ItemId = l.STOCKREF,
                ItemCode = l.ItemCode,
                ItemName = l.ItemName,
                Quantity = l.AMOUNT,
                UnitCode = l.UnitCode,
                Price = l.PRICE,
                Total = l.TOTAL,
                DiscountRate = l.DISCPER,
                VatRate = l.VAT,
                VatAmount = l.VATAMNT,
                VatBase = l.VATMATRAH,
                NetTotal = l.LINENET,
                WarehouseNumber = l.SOURCEINDEX,
                OrderId = l.ORDFICHEREF,
                OrderLineId = l.ORDTRANSREF,
                OrderNumber = l.OrderNumber,
                ReceiptId = l.STFICHEREF,
                Note = l.LINEEXP
            }).ToList();
    }
}
