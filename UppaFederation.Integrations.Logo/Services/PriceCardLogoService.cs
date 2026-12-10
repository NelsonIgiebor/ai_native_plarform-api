using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.PriceCard;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.PriceCard;
using Dapper;
using Microsoft.Data.SqlClient; 

namespace UppaFederation.Integrations.Logo.Services;

public class PriceCardLogoService : BaseLogoService
{
    public PriceCardLogoService(ILogoSettingProvider logoSettingProvider) : base(logoSettingProvider)
    {
    }
    public async Task<BaseLogoResponse<GetPriceCardLogoResponse>> GetPriceCardsAsync(GetPriceCardLogoRequest getPriceCardLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getPriceCardLogoRequest);
        var logoCustomerResponse = new BaseLogoResponse<GetPriceCardLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            logoCustomerResponse.Message = logoSettingResponse.Message;
            return logoCustomerResponse;
        }
        try
        {
            string query = $@"select * from LG_{logoSettingResponse.Data.StrFirmNr}_PRCLIST AS P WITH (NOLOCK)
                               Left Join LG_{logoSettingResponse.Data.StrFirmNr}_ITEMS AS I WITH (NOLOCK) ON I.LOGICALREF = P.CARDREF
                               where P.ENDDATE >= GETDATE() AND P.PTYPE = 2 AND P.ACTIVE = 0 AND I.CODE = @ProductStockCode";
            using (SqlConnection connection = new SqlConnection(logoSettingResponse.Data.ConnectionString))
            {
                await connection.OpenAsync();
                var sqlResponse = (await connection.QueryAsync<GetPriceCardLogoApiResponse>(
                    query, new { ProductStockCode = getPriceCardLogoRequest.ProductStockCode ?? "" })).ToList();
                // Price cards of one product are not paged: both totals are the returned count.
                logoCustomerResponse.Total = logoCustomerResponse.FilteredTotal = sqlResponse.Count;
                logoCustomerResponse.DataList = sqlResponse.Select(f => new GetPriceCardLogoResponse
                {
                    Code = f.GRPCODE,
                    Price = f.PRICE,
                    TaxInclued = f.INCVAT == 1 ? true : false,
                    Currency = f.CURRENCY == 160 ? 1 : f.CURRENCY == 1 ? 2 : 3
                }).ToList();
            }
            logoCustomerResponse.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logoCustomerResponse.Message = e.Message;
        }
        return logoCustomerResponse;
    }
}
