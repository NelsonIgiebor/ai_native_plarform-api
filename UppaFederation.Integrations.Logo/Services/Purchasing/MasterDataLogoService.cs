using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Purchasing;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Purchasing;
using UppaFederation.Integrations.Logo.Responses.Token;

namespace UppaFederation.Integrations.Logo.Services.Purchasing;

/// <summary>Suppliers, materials, services, units and stock balances, read with SQL.</summary>
public class MasterDataLogoService : PurchasingLogoServiceBase
{
    private readonly LogoPurchasingOptions purchasing;

    public MasterDataLogoService(ILogoSettingProvider logoSettingProvider, IOptions<LogoOptions> options, ILogger<MasterDataLogoService> logger)
        : base(logoSettingProvider, logger)
    {
        purchasing = options.Value.Purchasing;
    }

    // ---- Suppliers (CLCARD) ----

    public Task<BaseLogoResponse<SupplierLogoResponse>> GetSuppliersAsync(GetSupplierLogoRequest request) =>
        ListAsync<AccountRow, SupplierLogoResponse>(request, s =>
        {
            var query = new ListQuery
            {
                Select = $"SELECT CL.*, {LogoSql.ChangedAt("CL")} AS ChangedAt",
                From = $" FROM {LogoSql.Table(s, "CLCARD")} AS CL WITH (NOLOCK)",
                OrderBy = "CL.LOGICALREF"
            };
            query.BaseFilters.Add($"CL.CARDTYPE IN ({LogoSql.IntList(purchasing.SupplierTypes())})");
            if (!request.IncludeInactive) query.BaseFilters.Add("CL.ACTIVE = 0");
            LogoSql.AddLike(query.Filters, query.Parameters, "CL.CODE", "Code", Trimmed(request.Code));
            LogoSql.AddLike(query.Filters, query.Parameters, "CL.DEFINITION_", "Title", Trimmed(request.Title));
            if (Trimmed(request.TaxNumber) is { } taxNumber)
            {
                query.Filters.Add("(CL.TAXNR = @TaxNumber OR CL.TCKNO = @TaxNumber)");
                query.Parameters.Add("TaxNumber", taxNumber);
            }
            LogoSql.AddChangedSince(query.Filters, query.Parameters, "CL", request.ModifiedSince);
            return query;
        }, MapSupplier);

    /// <summary>One account by Logo id, whatever its card type (CardType tells whether it is a supplier).</summary>
    public async Task<BaseLogoResponse<SupplierLogoResponse>> GetSupplierAsync(int id, GetSupplierLogoRequest request)
    {
        ById(request);
        var list = await ListAsync<AccountRow, SupplierLogoResponse>(request, s =>
        {
            var query = new ListQuery
            {
                Select = $"SELECT CL.*, {LogoSql.ChangedAt("CL")} AS ChangedAt",
                From = $" FROM {LogoSql.Table(s, "CLCARD")} AS CL WITH (NOLOCK)",
                OrderBy = "CL.LOGICALREF"
            };
            LogoSql.AddEquals(query.Filters, query.Parameters, "CL.LOGICALREF", "Id", id);
            return query;
        }, MapSupplier);
        return ToSingle(list, $"Account {id} not found.");
    }

    private static SupplierLogoResponse MapSupplier(AccountRow r, GetTokenLogoResponse s) => new()
    {
        FirmNumber = s.FirmNumber,
        Id = r.LOGICALREF,
        Code = r.CODE,
        Title = r.DEFINITION_,
        Name = r.NAME,
        Surname = r.SURNAME,
        IsPerson = r.ISPERSCOMP == 1,
        TaxNumber = r.TAXNR,
        TaxOffice = r.TAXOFFICE,
        TaxOfficeCode = r.TAXOFFCODE,
        IdentityNumber = r.TCKNO,
        Address = Join(r.ADDR1, r.ADDR2),
        City = r.CITY,
        District = r.TOWN,
        Neighborhood = r.DISTRICT,
        Country = r.COUNTRY,
        PostalCode = r.POSTCODE,
        PhoneNumber = Join(r.TELCODES1, r.TELNRS1),
        Email = r.EMAILADDR,
        ContactPerson = r.INCHARGE,
        SpecialCode = r.SPECODE,
        AuthCode = r.CYPHCODE,
        CardType = r.CARDTYPE,
        CardTypeName = LogoCodes.AccountCardTypeName(r.CARDTYPE),
        CurrencyType = r.CCURRENCY,
        UpdatedAt = r.ChangedAt,
        IsActive = r.ACTIVE == 0
    };

    // ---- Materials (ITEMS) ----

    public Task<BaseLogoResponse<MaterialLogoResponse>> GetMaterialsAsync(GetMaterialLogoRequest request) =>
        ListAsync<ItemRow, MaterialLogoResponse>(request, s =>
        {
            var query = MaterialQuery(s);
            query.BaseFilters.Add($"I.CARDTYPE NOT IN ({LogoSql.IntList(purchasing.ExcludedMaterialTypes())})");
            if (!request.IncludeInactive) query.BaseFilters.Add("I.ACTIVE = 0");
            LogoSql.AddLike(query.Filters, query.Parameters, "I.CODE", "Code", Trimmed(request.Code));
            LogoSql.AddLike(query.Filters, query.Parameters, "I.NAME", "Name", Trimmed(request.Name));
            LogoSql.AddEquals(query.Filters, query.Parameters, "I.STGRPCODE", "GroupCode", Trimmed(request.GroupCode));
            LogoSql.AddEquals(query.Filters, query.Parameters, "I.CARDTYPE", "CardType", request.CardType);
            // Stock movements do not change the card's modified date; use /stock-balances for quantities.
            LogoSql.AddChangedSince(query.Filters, query.Parameters, "I", request.ModifiedSince);
            return query;
        }, MapMaterial);

    public async Task<BaseLogoResponse<MaterialLogoResponse>> GetMaterialAsync(int id, GetMaterialLogoRequest request)
    {
        ById(request);
        var list = await ListAsync<ItemRow, MaterialLogoResponse>(request, s =>
        {
            var query = MaterialQuery(s);
            LogoSql.AddEquals(query.Filters, query.Parameters, "I.LOGICALREF", "Id", id);
            return query;
        }, MapMaterial);
        return ToSingle(list, $"Material {id} not found.");
    }

    private static ListQuery MaterialQuery(GetTokenLogoResponse s) => new()
    {
        Select = $@"SELECT I.*, {LogoSql.ChangedAt("I")} AS ChangedAt,
                (SELECT TOP (1) U.CODE FROM {LogoSql.Table(s, "UNITSETF")} AS U WITH (NOLOCK) WHERE U.LOGICALREF = I.UNITSETREF) AS UnitSetCode,
                (SELECT TOP (1) L.CODE FROM {LogoSql.Table(s, "UNITSETL")} AS L WITH (NOLOCK) WHERE L.UNITSETREF = I.UNITSETREF AND L.MAINUNIT = 1) AS MainUnitCode,
                (SELECT TOP (1) M.CODE FROM {LogoSql.Table(s, "MARK")} AS M WITH (NOLOCK) WHERE M.LOGICALREF = I.MARKREF) AS BrandCode,
                (SELECT TOP (1) B.BARCODE FROM {LogoSql.Table(s, "UNITBARCODE")} AS B WITH (NOLOCK) WHERE B.ITEMREF = I.LOGICALREF ORDER BY B.LOGICALREF) AS Barcode",
        From = $" FROM {LogoSql.Table(s, "ITEMS")} AS I WITH (NOLOCK)",
        OrderBy = "I.LOGICALREF"
    };

    private static MaterialLogoResponse MapMaterial(ItemRow r, GetTokenLogoResponse s) => new()
    {
        FirmNumber = s.FirmNumber,
        Id = r.LOGICALREF,
        Code = r.CODE,
        Name = r.NAME,
        Name2 = r.NAME2,
        CardType = r.CARDTYPE,
        CardTypeName = LogoCodes.MaterialCardTypeName(r.CARDTYPE),
        GroupCode = r.STGRPCODE,
        SpecialCode = r.SPECODE,
        AuthCode = r.CYPHCODE,
        ProducerCode = r.PRODUCERCODE,
        BrandCode = r.BrandCode,
        Barcode = r.Barcode,
        UnitSetId = r.UNITSETREF,
        UnitSetCode = r.UnitSetCode,
        MainUnitCode = r.MainUnitCode,
        VatRate = r.VAT,
        UpdatedAt = r.ChangedAt,
        IsActive = r.ACTIVE == 0
    };

    // ---- Services (SRVCARD) ----

    public Task<BaseLogoResponse<ServiceCardLogoResponse>> GetServicesAsync(GetServiceCardLogoRequest request) =>
        ListAsync<ServiceCardRow, ServiceCardLogoResponse>(request, s =>
        {
            var query = ServiceQuery(s);
            if (!request.IncludeInactive) query.BaseFilters.Add("S.ACTIVE = 0");
            LogoSql.AddLike(query.Filters, query.Parameters, "S.CODE", "Code", Trimmed(request.Code));
            LogoSql.AddLike(query.Filters, query.Parameters, "S.DEFINITION_", "Name", Trimmed(request.Name));
            LogoSql.AddEquals(query.Filters, query.Parameters, "S.CARDTYPE", "CardType", request.CardType);
            LogoSql.AddChangedSince(query.Filters, query.Parameters, "S", request.ModifiedSince);
            return query;
        }, MapService);

    public async Task<BaseLogoResponse<ServiceCardLogoResponse>> GetServiceAsync(int id, GetServiceCardLogoRequest request)
    {
        ById(request);
        var list = await ListAsync<ServiceCardRow, ServiceCardLogoResponse>(request, s =>
        {
            var query = ServiceQuery(s);
            LogoSql.AddEquals(query.Filters, query.Parameters, "S.LOGICALREF", "Id", id);
            return query;
        }, MapService);
        return ToSingle(list, $"Service card {id} not found.");
    }

    private static ListQuery ServiceQuery(GetTokenLogoResponse s) => new()
    {
        Select = $@"SELECT S.*, {LogoSql.ChangedAt("S")} AS ChangedAt,
                (SELECT TOP (1) U.CODE FROM {LogoSql.Table(s, "UNITSETF")} AS U WITH (NOLOCK) WHERE U.LOGICALREF = S.UNITSETREF) AS UnitSetCode,
                (SELECT TOP (1) L.CODE FROM {LogoSql.Table(s, "UNITSETL")} AS L WITH (NOLOCK) WHERE L.UNITSETREF = S.UNITSETREF AND L.MAINUNIT = 1) AS MainUnitCode",
        From = $" FROM {LogoSql.Table(s, "SRVCARD")} AS S WITH (NOLOCK)",
        OrderBy = "S.LOGICALREF"
    };

    private static ServiceCardLogoResponse MapService(ServiceCardRow r, GetTokenLogoResponse s) => new()
    {
        FirmNumber = s.FirmNumber,
        Id = r.LOGICALREF,
        Code = r.CODE,
        Name = r.DEFINITION_,
        CardType = r.CARDTYPE,
        CardTypeName = LogoCodes.ServiceCardTypeName(r.CARDTYPE),
        SpecialCode = r.SPECODE,
        AuthCode = r.CYPHCODE,
        UnitSetId = r.UNITSETREF,
        UnitSetCode = r.UnitSetCode,
        MainUnitCode = r.MainUnitCode,
        VatRate = r.VAT,
        UpdatedAt = r.ChangedAt,
        IsActive = r.ACTIVE == 0
    };

    // ---- Units (UNITSETF + UNITSETL) ----

    public Task<BaseLogoResponse<UnitSetLogoResponse>> GetUnitSetsAsync(GetUnitSetLogoRequest request) =>
        ListAsync<UnitSetRow, UnitSetLogoResponse>(request, s =>
        {
            var query = new ListQuery
            {
                Select = "SELECT U.*",
                From = $" FROM {LogoSql.Table(s, "UNITSETF")} AS U WITH (NOLOCK)",
                OrderBy = "U.LOGICALREF"
            };
            LogoSql.AddLike(query.Filters, query.Parameters, "U.CODE", "Code", Trimmed(request.Code));
            LogoSql.AddLike(query.Filters, query.Parameters, "U.NAME", "Name", Trimmed(request.Name));
            return query;
        },
        (r, s) => new UnitSetLogoResponse { FirmNumber = s.FirmNumber, Id = r.LOGICALREF, Code = r.CODE, Name = r.NAME },
        async (connection, s, sets) =>
        {
            var lines = await LogoSql.QueryByIdsAsync<UnitLineRow>(connection,
                $"SELECT L.* FROM {LogoSql.Table(s, "UNITSETL")} AS L WITH (NOLOCK) WHERE L.UNITSETREF IN @Ids ORDER BY L.UNITSETREF, L.LINENR",
                sets.Select(x => x.Id), s.CommandTimeoutSeconds);
            var bySet = lines.ToLookup(l => l.UNITSETREF);
            foreach (var set in sets)
                set.Units = bySet[set.Id].Select(l => new UnitLogoResponse
                {
                    Id = l.LOGICALREF,
                    Code = l.CODE,
                    Name = l.NAME,
                    LineNumber = l.LINENR,
                    IsMain = l.MAINUNIT == 1,
                    ConversionFactor1 = l.CONVFACT1,
                    ConversionFactor2 = l.CONVFACT2
                }).ToList();
        });

    // ---- Stock balances (GNTOTST) ----

    public Task<BaseLogoResponse<StockBalanceLogoResponse>> GetStockBalancesAsync(GetStockBalanceLogoRequest request) =>
        ListAsync<StockRow, StockBalanceLogoResponse>(request, s =>
        {
            var query = new ListQuery
            {
                Select = $@"SELECT S.STOCKREF AS MaterialId, I.CODE AS MaterialCode, I.NAME AS MaterialName, S.INVENNO AS WarehouseNumber,
                        ISNULL(S.ONHAND, 0) AS OnHand, ISNULL(S.RESERVED, 0) AS Reserved,
                        (SELECT TOP (1) L.CODE FROM {LogoSql.Table(s, "UNITSETL")} AS L WITH (NOLOCK) WHERE L.UNITSETREF = I.UNITSETREF AND L.MAINUNIT = 1) AS UnitCode",
                From = $" FROM {LogoSql.PeriodView(s, "GNTOTST")} AS S WITH (NOLOCK) INNER JOIN {LogoSql.Table(s, "ITEMS")} AS I WITH (NOLOCK) ON I.LOGICALREF = S.STOCKREF",
                OrderBy = "S.STOCKREF, S.INVENNO"
            };
            // INVENNO = -1 is Logo's total over all warehouses; it is returned only when asked for.
            if (request.WarehouseNumber is { } warehouse)
            {
                query.BaseFilters.Add("S.INVENNO = @Warehouse");
                query.Parameters.Add("Warehouse", warehouse);
            }
            else
            {
                query.BaseFilters.Add("S.INVENNO >= 0");
            }
            LogoSql.AddEquals(query.Filters, query.Parameters, "S.STOCKREF", "MaterialId", request.MaterialId);
            LogoSql.AddEquals(query.Filters, query.Parameters, "I.CODE", "MaterialCode", Trimmed(request.MaterialCode));
            if (!request.IncludeZero) query.Filters.Add("(ISNULL(S.ONHAND, 0) <> 0 OR ISNULL(S.RESERVED, 0) <> 0)");
            return query;
        },
        (r, s) => new StockBalanceLogoResponse
        {
            FirmNumber = s.FirmNumber,
            MaterialId = r.MaterialId,
            MaterialCode = r.MaterialCode,
            MaterialName = r.MaterialName,
            UnitCode = r.UnitCode,
            WarehouseNumber = r.WarehouseNumber,
            OnHand = r.OnHand,
            Reserved = r.Reserved,
            Available = r.OnHand - r.Reserved
        });
}
