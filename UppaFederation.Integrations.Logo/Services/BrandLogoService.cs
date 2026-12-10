using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Brand; 
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Brand; 
using Dapper;
using Microsoft.Data.SqlClient; 

namespace UppaFederation.Integrations.Logo.Services;

public class BrandLogoService : BaseLogoService
{
    public BrandLogoService(ILogoSettingProvider logoSettingProvider) : base(logoSettingProvider)
    {
    }
    public async Task<BaseLogoResponse<GetBrandLogoResponse>> GetBrandsAsync(GetBrandLogoRequest getBrandLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getBrandLogoRequest);
        var logoBrandResponse = new BaseLogoResponse<GetBrandLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            logoBrandResponse.Message = logoSettingResponse.Message;
            return logoBrandResponse;
        }
        try
        {
            var settings = logoSettingResponse.Data;
            var parameters = new DynamicParameters();
            var filters = new List<string>();
            LogoSql.AddLike(filters, parameters, "M.CODE", "Code", getBrandLogoRequest.Code);
            LogoSql.AddLike(filters, parameters, "M.DESCR", "Name", getBrandLogoRequest.Name);
            LogoSql.AddChangedSince(filters, parameters, "M", getBrandLogoRequest.ModifiedSince);

            var from = $" from LG_{settings.StrFirmNr}_MARK AS M WITH (NOLOCK)";
            string query = $"select M.*, {LogoSql.ChangedAt("M")} AS ChangedAt{from}";
            using (SqlConnection connection = new SqlConnection(settings.ConnectionString))
            {
                await connection.OpenAsync();
                logoBrandResponse.ServerTime = await LogoSql.ServerTimeAsync(connection);
                // Skip = 0 and Take = 0 keep the previous behavior: all brands in one response.
                var sqlResponse = await connection.QueryAsync<GetBrandLogoApiResponse>(
                    query + LogoSql.Where(filters) + LogoSql.Paging("M.LOGICALREF", getBrandLogoRequest, parameters), parameters);
                logoBrandResponse.Total = await connection.ExecuteScalarAsync<int>("select count(*)" + from);
                logoBrandResponse.FilteredTotal = await connection.ExecuteScalarAsync<int>("select count(*)" + from + LogoSql.Where(filters), parameters);
                logoBrandResponse.DataList = sqlResponse.Select(f => new GetBrandLogoResponse
                {
                    Code = f.CODE,
                    Name = f.DESCR,
                    Id = f.LOGICALREF,
                    CreatedAt = f.CAPIBLOCK_CREADEDDATE,
                    UpdatedAt = f.ChangedAt ?? f.CAPIBLOCK_CREADEDDATE
                }).ToList();
            }
            logoBrandResponse.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logoBrandResponse.Message = e.Message;
        }
        return logoBrandResponse;
    }
}
