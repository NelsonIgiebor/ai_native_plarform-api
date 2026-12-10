using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Product;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Product;
using Dapper;
using Microsoft.Data.SqlClient; 

namespace UppaFederation.Integrations.Logo.Services;

public class ProductLogoService : BaseLogoService
{

    public ProductLogoService(ILogoSettingProvider logoSettingProvider) : base(logoSettingProvider)
    {
    }
    public async Task<BaseLogoResponse<GetProductLogoResponse>> GetProductsAsync(GetProductLogoRequest getProductLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getProductLogoRequest);
        var logoProductResponse = new BaseLogoResponse<GetProductLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            logoProductResponse.Message = logoSettingResponse.Message;
            return logoProductResponse;
        }
        try
        {
            var settings = logoSettingResponse.Data;
            var parameters = new DynamicParameters();
            // Base filters define "all records" (Total); request filters narrow them (FilteredTotal).
            var baseFilters = new List<string> { "I.EXTACCESSFLAGS = 7" };
            if (!getProductLogoRequest.IncludeInactive) baseFilters.Add("I.ACTIVE = 0");
            var filters = new List<string>();
            LogoSql.AddLike(filters, parameters, "I.CODE", "StockCode", getProductLogoRequest.StockCode);
            LogoSql.AddLike(filters, parameters, "I.NAME", "Name", getProductLogoRequest.Name);
            // Note: stock quantity changes (GNTOTST) do not touch the item's modified date.
            LogoSql.AddChangedSince(filters, parameters, "I", getProductLogoRequest.ModifiedSince);
            var allFilters = baseFilters.Concat(filters).ToList();

            var from = $" FROM LG_{settings.StrFirmNr}_ITEMS as I WITH (NOLOCK)";
            string query = @$"SELECT
                                I.LOGICALREF,
                                I.CODE,
                                I.NAME,
                                ISNULL((Select Sum(ISNULL(S.ONHAND - S.RESERVED ,0)) From LV_{settings.StrFirmNr}_{settings.StrPeriodNr}_GNTOTST S Where S.STOCKREF = I.LOGICALREF And S.INVENNO in ({settings.WareHouseNumber}) ),0) 'STOCK',
                                I.VAT,
                                I.STGRPCODE,
                                (Select TOP(1) CODE FROM dbo.LG_{settings.StrFirmNr}_MARK AS M WHERE M.LOGICALREF = I.MARKREF) AS BRAND,
                                (SELECT TOP (1) BB.BARCODE FROM dbo.LG_{settings.StrFirmNr}_UNITBARCODE AS BB WHERE BB.ITEMREF = I.LOGICALREF ORDER BY CASE WHEN BB.BARCODE LIKE '0%' THEN 1 ELSE 0 END, BB.LOGICALREF) AS BARCODE,
                                I.ACTIVE,
                                I.CAPIBLOCK_MODIFIEDDATE,
                                {LogoSql.ChangedAt("I")} AS ChangedAt
                                {from}";
            using (SqlConnection connection = new SqlConnection(settings.ConnectionString))
            {
                await connection.OpenAsync();
                logoProductResponse.ServerTime = await LogoSql.ServerTimeAsync(connection);
                var sqlResponse = await connection.QueryAsync<GetProductLogoApiResponse>(
                    query + LogoSql.Where(allFilters) + LogoSql.Paging("I.LOGICALREF", getProductLogoRequest, parameters), parameters);
                logoProductResponse.Total = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*)" + from + LogoSql.Where(baseFilters), parameters);
                logoProductResponse.FilteredTotal = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*)" + from + LogoSql.Where(allFilters), parameters);
                logoProductResponse.DataList = sqlResponse.Select(f => new GetProductLogoResponse
                {
                    Barcode = f.BARCODE,
                    GroupCode = f.STGRPCODE,
                    Id = f.LOGICALREF,
                    Name = f.NAME,
                    ProductCode = f.CODE,
                    StockCode = f.CODE,
                    Stock = f.STOCK,
                    TaxRate = f.VAT,
                    Brand = f.BRAND,
                    UpdatedAt = f.ChangedAt,
                    IsActive = f.ACTIVE == 0
                }).ToList();
            }
            logoProductResponse.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logoProductResponse.Message = e.Message;
        }
        return logoProductResponse;
    }
    public async Task<BaseLogoResponse<GetProductLogoResponse>> GetProductAsync(GetProductLogoRequest getProductLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getProductLogoRequest);
        var logoProductResponse = new BaseLogoResponse<GetProductLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            logoProductResponse.Message = logoSettingResponse.Message;
            return logoProductResponse;
        }
        try
        {

            string query = @$"SELECT
                               I.LOGICALREF,
                               I.CODE,
                               I.NAME,
                               ISNULL((SELECT SUM(ISNULL(S.ONHAND - S.RESERVED, 0)) FROM LV_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_GNTOTST S WITH (NOLOCK) WHERE S.STOCKREF = I.LOGICALREF AND S.INVENNO IN ({logoSettingResponse.Data.WareHouseNumber})), 0) 'STOCK',
                               I.VAT,
                               I.STGRPCODE,
                               (SELECT TOP(1) BARCODE FROM dbo.LG_{logoSettingResponse.Data.StrFirmNr}_UNITBARCODE AS BB WHERE BB.ITEMREF = I.LOGICALREF AND BB.BARCODE NOT LIKE '0%') As BARCODE
                               FROM 
                               LG_{logoSettingResponse.Data.StrFirmNr}_ITEMS as I WITH (NOLOCK) 
                               WHERE I.ACTIVE = 0 AND I.LOGICALREF = @Id";
            using (SqlConnection connection = new SqlConnection(logoSettingResponse.Data.ConnectionString))
            {
                await connection.OpenAsync();
                var sqlResponse = await connection.QuerySingleOrDefaultAsync<GetProductLogoApiResponse>(query, new { Id = getProductLogoRequest.Id });
                if (sqlResponse is null)
                {
                    logoProductResponse.Message = "Product not found.";
                    return logoProductResponse;
                }
                logoProductResponse.Data = new GetProductLogoResponse();
                logoProductResponse.Data.Barcode = sqlResponse.BARCODE;
                logoProductResponse.Data.GroupCode = sqlResponse.STGRPCODE;
                logoProductResponse.Data.Id = sqlResponse.LOGICALREF;
                logoProductResponse.Data.Name = sqlResponse.NAME;
                logoProductResponse.Data.ProductCode = sqlResponse.CODE;
                logoProductResponse.Data.StockCode = sqlResponse.CODE;
                logoProductResponse.Data.Stock = sqlResponse.STOCK;
                logoProductResponse.Data.TaxRate = sqlResponse.VAT;
            }
            logoProductResponse.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logoProductResponse.Message = e.Message;
        }
        return logoProductResponse;
    }
}
