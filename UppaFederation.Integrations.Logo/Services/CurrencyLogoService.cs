using UppaFederation.Integrations.Logo.Providers; 
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Currency; 
using Dapper;
using Microsoft.Data.SqlClient; 

namespace UppaFederation.Integrations.Logo.Services;

public class CurrencyLogoService : BaseLogoService
{
    public CurrencyLogoService(ILogoSettingProvider logoSettingProvider) : base(logoSettingProvider)
    {
    }
    public async Task<BaseLogoResponse<GetCurrencyLogoResponse>> GetCurrenciesAsync(string firmNumber)
    {
        var logoSettingResponse = await GetLogoSettingAsync();
        var logoCurrencyResponse = new BaseLogoResponse<GetCurrencyLogoResponse>();
        try
        {
            // firmNumber becomes part of a table name, so it cannot be a SQL parameter: accept digits only.
            if (string.IsNullOrWhiteSpace(firmNumber) || firmNumber.Length > 3 || !firmNumber.All(char.IsAsciiDigit))
            {
                logoCurrencyResponse.Message = "firmNumber must be 1-3 digits.";
                return logoCurrencyResponse;
            }
            firmNumber = firmNumber.PadLeft(3, '0');
            string query = @$"Select * From dbo.LG_EXCHANGE_{firmNumber} As C WITH (NOLOCK)";
            List<string> filters = new List<string>();
            string paging = "";
            filters.Add($"C.EDATE = CONVERT(datetime,'{new DateTime(DateTime.Now.Year,DateTime.Now.Month,DateTime.Now.Day).ToString("yyyy-MM-dd HH:mm:ss")}')");
            using (SqlConnection connection = new SqlConnection(logoSettingResponse.Data.ConnectionString))
            {
                SqlCommand command = new SqlCommand($"{query} {(filters.Any() ? "Where " + string.Join(" AND ", filters) : "")} {paging}", connection);
                connection.Open();
                var sqlResponse = await connection.QueryAsync<GetCurrencyLogoResponse>(command.CommandText);
                logoCurrencyResponse.DataList = sqlResponse.ToList();
                logoCurrencyResponse.Total = logoCurrencyResponse.FilteredTotal = logoCurrencyResponse.DataList.Count();
            }
            logoCurrencyResponse.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logoCurrencyResponse.Message = e.Message;
        }
        return logoCurrencyResponse;
    }
}
