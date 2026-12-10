using UppaFederation.Integrations.Logo.Providers; 
using UppaFederation.Integrations.Logo.Requests.ShippingAddress;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.ShippingAddress;
using Dapper;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using RestSharp; 

namespace UppaFederation.Integrations.Logo.Services;

public class ShippingAddressLogoService : BaseLogoService
{
    public ShippingAddressLogoService(ILogoSettingProvider logoSettingProvider) : base(logoSettingProvider)
    {
    }
    private async Task<GetShippingAddressLogoApiResponse> GetShippingAddressAsync(GetShippingAddressLogoRequest getShippingAddressLogoRequest)
    {
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var shipInfoRequest = new RestRequest($"/ArpShipmentLocations/{getShippingAddressLogoRequest.Id}", Method.Get);
                shipInfoRequest.AddQueryParameter("expandLevel", "full");
                shipInfoRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                var serviceResponse = await restClient.ExecuteAsync<GetShippingAddressLogoApiResponse>(shipInfoRequest);
                if (serviceResponse.IsSuccessful)
                {
                    return serviceResponse.Data;
                }
                else
                {
                    return null;
                }
            }
        }
        catch (Exception e)
        {

        }
        return null;
    }
    public async Task<BaseLogoResponse<GetShippingAddressLogoResponse>> GetShippingAddresesAsync(GetShippingAddressLogoRequest getShippingAddressLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getShippingAddressLogoRequest);
        var logoShippingAddressResponse = new BaseLogoResponse<GetShippingAddressLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            logoShippingAddressResponse.Message = logoSettingResponse.Message;
            return logoShippingAddressResponse;
        }
        try
        {
            var settings = logoSettingResponse.Data;
            var parameters = new DynamicParameters();
            // Base filters define "all records" (Total); request filters narrow them (FilteredTotal).
            var baseFilters = new List<string>();
            if (!getShippingAddressLogoRequest.IncludeInactive) baseFilters.Add("s.ACTIVE = 0");
            var filters = new List<string>();
            LogoSql.AddLike(filters, parameters, "s.CODE", "Code", getShippingAddressLogoRequest.Code);
            LogoSql.AddLike(filters, parameters, "c.CODE", "CustomerCode", getShippingAddressLogoRequest.CustomerCode);
            if (getShippingAddressLogoRequest.CustomerId > 0)
            {
                filters.Add("s.CLIENTREF = @CustomerId");
                parameters.Add("CustomerId", getShippingAddressLogoRequest.CustomerId);
            }
            LogoSql.AddChangedSince(filters, parameters, "s", getShippingAddressLogoRequest.ModifiedSince);
            var allFilters = baseFilters.Concat(filters).ToList();

            var from = $@" From LG_{settings.StrFirmNr}_SHIPINFO as s WITH (NOLOCK)
                               Left Join LG_{settings.StrFirmNr}_CLCARD as c  WITH (NOLOCK) on s.CLIENTREF = c.LOGICALREF";
            string query = $"Select s.*, {LogoSql.ChangedAt("s")} As ChangedAt{from}";
            using (SqlConnection connection = new SqlConnection(settings.ConnectionString))
            {
                await connection.OpenAsync();
                logoShippingAddressResponse.ServerTime = await LogoSql.ServerTimeAsync(connection);
                var sqlResponse = await connection.QueryAsync<GetShippingAddresesLogoApiResponse>(
                    query + LogoSql.Where(allFilters) + LogoSql.Paging("s.LOGICALREF", getShippingAddressLogoRequest, parameters), parameters);
                logoShippingAddressResponse.Total = await connection.ExecuteScalarAsync<int>("Select Count(*)" + from + LogoSql.Where(baseFilters), parameters);
                logoShippingAddressResponse.FilteredTotal = await connection.ExecuteScalarAsync<int>("Select Count(*)" + from + LogoSql.Where(allFilters), parameters);
                logoShippingAddressResponse.DataList = sqlResponse.Select(f => new GetShippingAddressLogoResponse
                {
                    Address = f.ADDR1,
                    City = f.CITY,
                    Code = f.CODE,
                    District = f.DISTRICT,
                    Name = f.TITLE,
                    Neighborhood = f.TOWN,
                    PhoneNumber = f.TELCODES1 + f.TELNRS1,
                    Id = f.LOGICALREF,
                    CustomerId = f.CLIENTREF,
                    UpdatedAt = f.ChangedAt,
                    IsActive = f.ACTIVE == 0
                }).ToList();
                logoShippingAddressResponse.IsSuccessful = true;
            }
        }
        catch (Exception e)
        {
            logoShippingAddressResponse.Message = e.Message;
        }
        return logoShippingAddressResponse;
    }
    public async Task<BaseLogoResponse<AddShippingAddressLogoResponse>> AddShippingAddressAsync(AddShippingAddressLogoRequest addShippingAddressLogoRequest)
    {
        var logoShippingAddressResponse = new BaseLogoResponse<AddShippingAddressLogoResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                var addShippingAddressLogoApiRequest = new AddShippingAddressLogoApiRequest();
                addShippingAddressLogoApiRequest.CITY = addShippingAddressLogoRequest.City;
                addShippingAddressLogoApiRequest.ADDRESS1 = addShippingAddressLogoRequest.Address;
                addShippingAddressLogoApiRequest.CODE = addShippingAddressLogoRequest.Code;
                addShippingAddressLogoApiRequest.DESCRIPTION = addShippingAddressLogoRequest.Name;
                addShippingAddressLogoApiRequest.ARP_CODE = addShippingAddressLogoRequest.CustomerCode;
                addShippingAddressLogoApiRequest.COUNTRY = "TÜRKİYE";
                addShippingAddressLogoApiRequest.COUNTRY_CODE = "TR";
                addShippingAddressLogoApiRequest.DISTRICT = addShippingAddressLogoRequest.District;
                addShippingAddressLogoApiRequest.EMAIL_ADDR = "";
                addShippingAddressLogoApiRequest.FAX = "";
                addShippingAddressLogoApiRequest.INCHANGE = "";
                addShippingAddressLogoApiRequest.LATITUDE = "";
                addShippingAddressLogoApiRequest.LONGITUDE = "";
                addShippingAddressLogoApiRequest.POSTAL_CODE = "";
                addShippingAddressLogoApiRequest.TAX_NR = "";
                addShippingAddressLogoApiRequest.TAX_OFFICE = "";
                addShippingAddressLogoApiRequest.TCKNO = "";
                addShippingAddressLogoApiRequest.TELEPHONE1 = addShippingAddressLogoRequest.PhoneNumber;
                addShippingAddressLogoApiRequest.TOWN = addShippingAddressLogoRequest.Neighborhood;
                addShippingAddressLogoApiRequest.VAT_NR = "";
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var shipInfoRequest = new RestRequest("/ArpShipmentLocations", Method.Post);
                shipInfoRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                shipInfoRequest.AddJsonBody(addShippingAddressLogoApiRequest);
                var serviceResponse = await restClient.ExecuteAsync<AddShippingAddressLogoApiResponse>(shipInfoRequest);
                if (serviceResponse.IsSuccessful)
                {
                    logoShippingAddressResponse.Data = new AddShippingAddressLogoResponse();
                    logoShippingAddressResponse.Data.City = serviceResponse.Data.CITY;
                    logoShippingAddressResponse.Data.Address = serviceResponse.Data.ADDRESS1;
                    logoShippingAddressResponse.Data.Code = serviceResponse.Data.CODE;
                    logoShippingAddressResponse.Data.Name = serviceResponse.Data.DESCRIPTION;
                    logoShippingAddressResponse.Data.District = serviceResponse.Data.DISTRICT;
                    logoShippingAddressResponse.Data.Neighborhood = serviceResponse.Data.TOWN;
                    logoShippingAddressResponse.Data.PhoneNumber = serviceResponse.Data.TELEPHONE1;
                    logoShippingAddressResponse.IsSuccessful = true;
                    logoShippingAddressResponse.Message = "Adres başarıyla kaydedildi.";
                }
                else
                {
                    var logoResponse = JsonConvert.DeserializeObject<BaseLogoApiResponse>(serviceResponse.Content);
                    logoShippingAddressResponse.Message = logoResponse.Error ?? "Adres Eklenemedi.";
                }
            }
            else
            {
                logoShippingAddressResponse.Message = logoSettingResponse.Message ?? "Adres Eklenemedi.";
            }
        }
        catch (Exception e)
        {
            logoShippingAddressResponse.Message = e.Message;
        }
        return logoShippingAddressResponse;
    }
    public async Task<BaseLogoResponse<UpdateShippingAddressLogoResponse>> UpdateShippingAddressAsync(UpdateShippingAddressLogoRequest updateShippingAddressLogoRequest)
    {
        var logoShippingAddressResponse = new BaseLogoResponse<UpdateShippingAddressLogoResponse>();
        try
        {
            var getShippingAddresesResponse = await GetShippingAddresesAsync(new GetShippingAddressLogoRequest { Code = updateShippingAddressLogoRequest.Code, CustomerCode = updateShippingAddressLogoRequest.CustomerCode });
            var getShippingAddressResponse = await GetShippingAddressAsync(new GetShippingAddressLogoRequest { Id = getShippingAddresesResponse.DataList.FirstOrDefault().Id });
            var shippingAddress = getShippingAddressResponse;
            shippingAddress.ADDRESS1 = updateShippingAddressLogoRequest.Address;
            shippingAddress.CITY = updateShippingAddressLogoRequest.City;
            shippingAddress.CODE = updateShippingAddressLogoRequest.Code;
            shippingAddress.DESCRIPTION = updateShippingAddressLogoRequest.Name;
            shippingAddress.DISTRICT = updateShippingAddressLogoRequest.District;
            shippingAddress.TELEPHONE1 = updateShippingAddressLogoRequest.PhoneNumber;
            shippingAddress.TOWN = updateShippingAddressLogoRequest.Neighborhood;
            var logoErpSettingResponse = await GetLogoSettingAsync();
            if (logoErpSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoErpSettingResponse.Data.ApiUrl);
                var shipInfoRequest = new RestRequest($"/ArpShipmentLocations/{shippingAddress.DATA_REFERENCE}", Method.Put);
                shipInfoRequest.AddHeader("Authorization", $"Bearer {logoErpSettingResponse.Data.access_token}");
                shipInfoRequest.AddJsonBody(shippingAddress);
                var serviceResponse = await restClient.ExecuteAsync<UpdateShippingAddressLogoApiResponse>(shipInfoRequest);
                if (serviceResponse.IsSuccessful)
                {
                    logoShippingAddressResponse.Data = new UpdateShippingAddressLogoResponse();
                    logoShippingAddressResponse.Data.Address = serviceResponse.Data.ADDRESS1;
                    logoShippingAddressResponse.Data.City = serviceResponse.Data.CITY;
                    logoShippingAddressResponse.Data.Code = serviceResponse.Data.CODE;
                    logoShippingAddressResponse.Data.District = serviceResponse.Data.DISTRICT;
                    logoShippingAddressResponse.Data.Id = serviceResponse.Data.DATA_REFERENCE;
                    logoShippingAddressResponse.Data.Name = serviceResponse.Data.DESCRIPTION;
                    logoShippingAddressResponse.Data.Neighborhood = serviceResponse.Data.TOWN;
                    logoShippingAddressResponse.Data.PhoneNumber = serviceResponse.Data.TELEPHONE1;
                    logoShippingAddressResponse.IsSuccessful = true;
                    logoShippingAddressResponse.Message = "Adres başarıyla kaydedildi.";
                }
                else
                {
                    var logoResponse = JsonConvert.DeserializeObject<BaseLogoApiResponse>(serviceResponse.Content);
                    logoShippingAddressResponse.Message = logoResponse.Error ?? "Adres güncellenemedi.";
                }
            }
            else
            {
                logoShippingAddressResponse.Message = logoErpSettingResponse.Message ?? "Adres güncellenemedi.";
            }
        }
        catch (Exception e)
        {
            logoShippingAddressResponse.Message = e.Message;
        }
        return logoShippingAddressResponse;
    }
   
}
