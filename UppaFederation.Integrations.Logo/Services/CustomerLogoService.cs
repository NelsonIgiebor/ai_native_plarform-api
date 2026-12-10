using UppaFederation.Integrations.Logo.Providers; 
using UppaFederation.Integrations.Logo.Requests.Customer;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Customer;
using Dapper;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using RestSharp; 

namespace UppaFederation.Integrations.Logo.Services;

public class CustomerLogoService : BaseLogoService
{
    public CustomerLogoService(ILogoSettingProvider tokenProvider) : base(tokenProvider)
    {
    }
    public async Task<BaseLogoResponse<GetCustomerLogoResponse>> GetCustomersAsync(GetCustomerLogoRequest getCustomerLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getCustomerLogoRequest);
        var logoCustomerResponse = new BaseLogoResponse<GetCustomerLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            logoCustomerResponse.Message = logoSettingResponse.Message;
            return logoCustomerResponse;
        }
        try
        {
            var settings = logoSettingResponse.Data;
            var parameters = new DynamicParameters();
            // Base filters define "all records" (Total); request filters narrow them (FilteredTotal).
            var baseFilters = new List<string> { "CL.EXTACCESSFLAGS in (1,3)" };
            if (!getCustomerLogoRequest.IncludeInactive) baseFilters.Add("CL.ACTIVE = 0");
            var filters = new List<string>();
            LogoSql.AddLike(filters, parameters, "CL.CODE", "Code", getCustomerLogoRequest.Code);
            LogoSql.AddLike(filters, parameters, "CL.NAME", "Name", getCustomerLogoRequest.Name);
            LogoSql.AddLike(filters, parameters, "CL.DEFINITION_", "Tittle", getCustomerLogoRequest.Tittle);
            LogoSql.AddLike(filters, parameters, "CL.SURNAME", "Surname", getCustomerLogoRequest.Surname);
            LogoSql.AddLike(filters, parameters, "CL.TAXNR", "TaxNumber", getCustomerLogoRequest.TaxNumber);
            LogoSql.AddLike(filters, parameters, "CL.TCKNO", "TCKN", getCustomerLogoRequest.TCKN);
            LogoSql.AddLike(filters, parameters, "CL.TAXOFFICE", "TaxOffice", getCustomerLogoRequest.TaxOffice);
            LogoSql.AddChangedSince(filters, parameters, "CL", getCustomerLogoRequest.ModifiedSince);
            var allFilters = baseFilters.Concat(filters).ToList();

            var from = $" From LG_{settings.StrFirmNr}_CLCARD as CL WITH (NOLOCK)";
            string query = $"Select CL.*, IsNull(L.ORDRISKLIMIT,0) As RiskLimit, {LogoSql.ChangedAt("CL")} As ChangedAt{from}" +
                           $" Left Join dbo.LG_{settings.StrFirmNr}_{settings.StrPeriodNr}_CLRNUMS As L ON CL.LOGICALREF = L.CLCARDREF";
            using (SqlConnection connection = new SqlConnection(settings.ConnectionString))
            {
                await connection.OpenAsync();
                logoCustomerResponse.ServerTime = await LogoSql.ServerTimeAsync(connection);
                var sqlResponse = await connection.QueryAsync<GetCustomersLogoApiResponse>(
                    query + LogoSql.Where(allFilters) + LogoSql.Paging("CL.LOGICALREF", getCustomerLogoRequest, parameters), parameters);
                logoCustomerResponse.Total = await connection.ExecuteScalarAsync<int>("Select Count(*)" + from + LogoSql.Where(baseFilters), parameters);
                logoCustomerResponse.FilteredTotal = await connection.ExecuteScalarAsync<int>("Select Count(*)" + from + LogoSql.Where(allFilters), parameters);
                logoCustomerResponse.DataList = sqlResponse.Select(f => new GetCustomerLogoResponse
                {
                    Address = f.ADDR1 + " " + f.ADDR2,
                    City = f.CITY,
                    Code = f.CODE,
                    District = f.TOWN,
                    Id = f.LOGICALREF,
                    Name = f.NAME,
                    PhoneNumber = f.TELCODES1 + f.TELNRS1,
                    Surname = f.SURNAME,
                    TaxNumber = f.TAXNR,
                    TaxOffice = f.TAXOFFCODE,
                    TCKN = f.TCKNO,
                    Tittle = f.DEFINITION_,
                    Neighborhood = f.DISTRICT,
                    Type = f.ISPERSCOMP == 1 ? 2 : 1,
                    RiskLimit = f.RiskLimit,
                    UpdatedAt = f.ChangedAt,
                    IsActive = f.ACTIVE == 0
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
    public async Task<BaseLogoResponse<GetCustomerLogoApiResponse>> GetCustomerAsync(GetCustomerLogoRequest getCustomerLogoRequest)
    {
        var logoSettingResponse = await GetLogoSettingAsync();
        var logoCustomerResponse = new BaseLogoResponse<GetCustomerLogoApiResponse>();
        try
        {
            if (logoSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);

                var currentRequest = new RestRequest($"/Arps/{getCustomerLogoRequest.Id}", Method.Get);
                currentRequest.AddQueryParameter("expandLevel", "full");
                currentRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                var serviceResponse = await restClient.ExecuteAsync<GetCustomerLogoApiResponse>(currentRequest);
                if (serviceResponse.IsSuccessful)
                {
                    logoCustomerResponse.Data = serviceResponse.Data;
                    logoCustomerResponse.IsSuccessful = true;
                    logoCustomerResponse.Message = "Cari getir işlemi başarılı";
                }
                else
                {
                    logoCustomerResponse.Message = serviceResponse.ErrorMessage;
                }
            }
            else
            {
                logoCustomerResponse.Message = logoSettingResponse.Message.ToString();
            }
        }
        catch (Exception e)
        {
            logoCustomerResponse.Message = e.Message;
        }
        return logoCustomerResponse;
    }
    public async Task<BaseLogoResponse<AddCustomerLogoResponse>> AddCustomerAsync(AddCustomerLogoRequest addCustomerLogoRequest)
    {
        var logoCustomerResponse = new BaseLogoResponse<AddCustomerLogoResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                AddCustomerLogoApiRequest customer = new AddCustomerLogoApiRequest();
                customer.CODE = "~";
                customer.ACCOUNT_TYPE = 3;
                customer.ADDRESS1 = addCustomerLogoRequest.Address;
                customer.CITY = addCustomerLogoRequest.City;
                customer.COUNTRY = "TÜRKİYE";
                customer.COUNTRY_CODE = "TR";
                customer.DISTRICT = addCustomerLogoRequest.District;
                customer.E_MAIL = "";
                customer.NAME = addCustomerLogoRequest.Name?.Trim();
                customer.PERSCOMPANY = addCustomerLogoRequest.Type == 1 ? 0 : 1;
                customer.RECORD_STATUS = 0;
                customer.SURNAME = addCustomerLogoRequest.Surname?.Trim();
                customer.TAX_ID = addCustomerLogoRequest.TaxNumber;
                customer.TAX_OFFICE = addCustomerLogoRequest.TaxOffice;
                customer.TCKNO = addCustomerLogoRequest.TCKN;
                customer.TITLE = addCustomerLogoRequest.Type == 1 ? addCustomerLogoRequest.Tittle?.Trim() : addCustomerLogoRequest.Name?.Trim() + " " + addCustomerLogoRequest.Surname?.Trim();
                customer.TOWN = addCustomerLogoRequest.Neighborhood;
                customer.PURCHBRWS = 1;
                customer.SALESBRWS = 1;
                customer.IMPBRWS = 1;
                customer.EXPBRWS = 1;
                customer.FINBRWS = 1;
                customer.PROFILE_ID = 2;
                customer.PROFILEID_DESP = 1;
                customer.CREATE_WH_FICHE = 1;
                customer.POSTAL_CODE = "";
                customer.TELEPHONE1_CODE = "";
                customer.TELEPHONE1 = addCustomerLogoRequest.PhoneNumber;
                customer.TELEPHONE2_CODE = "";
                customer.TELEPHONE2 = "";
                customer.AUTH_CODE = "";
                customer.AUXIL_CODE = "";
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var currentRequest = new RestRequest("/Arps", Method.Post);
                currentRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                currentRequest.AddJsonBody(customer);
                var serviceResponse = await restClient.ExecuteAsync<GetCustomerLogoApiResponse>(currentRequest);
                if (serviceResponse.IsSuccessful)
                {
                    var createdId = serviceResponse.Data.INTERNAL_REFERENCE;
                    // The record already exists in Logo at this point. A failing read-back must not turn this
                    // into an error: callers would retry and create a duplicate.
                    GetCustomerLogoApiResponse? created = null;
                    try { created = (await GetCustomerAsync(new GetCustomerLogoRequest { Id = createdId })).Data; } catch { }

                    logoCustomerResponse.Data = new AddCustomerLogoResponse();
                    logoCustomerResponse.Data.Id = createdId;
                    if (created is not null)
                    {
                        logoCustomerResponse.Data.Address = created.ADDRESS1 + " " + created.ADDRESS2;
                        logoCustomerResponse.Data.Code = created.CODE;
                        logoCustomerResponse.Data.District = created.DISTRICT;
                        logoCustomerResponse.Data.TCKN = created.TCKNO;
                        logoCustomerResponse.Data.City = created.CITY;
                        logoCustomerResponse.Data.Name = created.NAME;
                        logoCustomerResponse.Data.Neighborhood = created.TOWN;
                        logoCustomerResponse.Data.PhoneNumber = created.TELEPHONE1_CODE + created.TELEPHONE1;
                        logoCustomerResponse.Data.Surname = created.SURNAME;
                        logoCustomerResponse.Data.TaxNumber = created.TAX_ID;
                        logoCustomerResponse.Data.TaxOffice = created.TAX_OFFICE;
                        logoCustomerResponse.Data.Tittle = created.TITLE;
                        logoCustomerResponse.Data.Type = created.PERSCOMPANY == 1 ? 2 : 1;
                    }
                    else
                    {
                        logoCustomerResponse.Data.Code = addCustomerLogoRequest.Code;
                        logoCustomerResponse.Data.Name = addCustomerLogoRequest.Name;
                        logoCustomerResponse.Data.Surname = addCustomerLogoRequest.Surname;
                        logoCustomerResponse.Data.Tittle = addCustomerLogoRequest.Tittle;
                        logoCustomerResponse.Data.Type = addCustomerLogoRequest.Type;
                    }
                    try { await CheckEInvoiceAsync(createdId); } catch { }
                    logoCustomerResponse.IsSuccessful = true;
                    logoCustomerResponse.Message = created is null
                        ? "Cari kaydedildi; kayıt detayları Logo'dan okunamadı."
                        : "Cari başarıyla kaydedildi.";
                }
                else
                {
                    var logoResponse = JsonConvert.DeserializeObject<BaseLogoApiResponse>(serviceResponse.Content);
                    logoCustomerResponse.Message = logoResponse.Error ?? "Cari Eklenemedi.";
                }
            }
            else
            {
                logoCustomerResponse.Message = logoSettingResponse.Message ?? "Cari Eklenemedi.";
            }
        }
        catch (Exception e)
        {
            logoCustomerResponse.Message = e.Message.ToString();
        }
        return logoCustomerResponse;
    }
    public async Task<bool> CheckEInvoiceAsync(int id)
    {
        var response = false;
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var checkEinvoceRequest = new RestRequest($"/methods/ARPEInvoiceCheck/{id}", Method.Get);
                checkEinvoceRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                var serviceResponse = await restClient.ExecuteAsync(checkEinvoceRequest);
                if (!serviceResponse.Content.Contains("The request is invalid."))
                {
                    response = true;
                }
            }
        }
        catch (Exception)
        {

        }
        return response;
    }
    public async Task<BaseLogoResponse<GetCustomerExtractLogoResponse>> GetCurrentExtractAsnyc(GetCustomerExtractLogoRequest getCustomerExtractLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getCustomerExtractLogoRequest);
        var response = new BaseLogoResponse<GetCustomerExtractLogoResponse>();
        if (!logoSettingResponse.IsSuccessful)
        {
            response.Message = logoSettingResponse.Message;
            return response;
        }
        try
        {
            string query = $@"SELECT * from (SELECT
                T.[CARI_HESAP_KODU] As CustomerCode,T.ACIKLAMA as CustomerDefination,T.TARIH As Date ,T.FIS_NO As FicheNo,T.FIS_TURU As FicheType,T.BELGE_NO as DocNo,T.SATIR_ACIKLAMASI As Defination,T.BORC As Debit,T.ALACAK As Credit ,
                ROUND((SUM(T.Tutar) OVER (ORDER BY NR)),2) AS Balance, T.NR
                FROM (
                SELECT  TOP 100 PERCENT
                ROW_NUMBER() OVER (ORDER BY (CTRNS.DATE_)) AS NR,
                CLNTC.CODE [CARI_HESAP_KODU],
                CLNTC.DEFINITION_ [ACIKLAMA],
                CTRNS.DATE_ TARIH,
                CTRNS.TRANNO [FIS_NO],
                CASE ((CTRNS.MODULENR*100)+CTRNS.TRCODE)
                            WHEN 381 THEN 'Satış Siparişi'
                            WHEN 382 THEN 'Satınalma Siparişi'
                            WHEN 431 THEN 'Satın Alma Faturası'
                            WHEN 432 THEN 'Perakende Satış İade Faturası'
                            WHEN 433 THEN 'Toptan Satış İade Faturası'
                            WHEN 434 THEN 'Alınan Hizmet Faturası'
                            WHEN 435 THEN 'Alınan Proforma Faturası'
                            WHEN 436 THEN 'Alım İade Faturası'
                            WHEN 437 THEN 'Perakende Satış Faturası'
                            WHEN 438 THEN 'Toptan Satış Faturası'
                            WHEN 439 THEN 'Verilen Hizmet Faturası'
                            WHEN 440 THEN 'Verilen Proforma Faturası'
                            WHEN 441 THEN 'Verilen Vade Farkı Faturası'
                            WHEN 442 THEN 'Alınan Vade Farkı Faturası'
                            WHEN 443 THEN 'Alınan Fiyat Farkı Faturası'
                            WHEN 444 THEN 'Verilen Fiyat Farkı Faturası'
                            WHEN 456 THEN 'Müstahsil Makbuzu'
                            WHEN 501 THEN 'Nakit Tahsilat'
                            WHEN 502 THEN 'Nakit Ödeme'
                            WHEN 503 THEN 'Borç Dekontu'
                            WHEN 504 THEN 'Alacak Dekontu'
                            WHEN 505 THEN 'Virman İşlemi'
                            WHEN 506 THEN 'Kur Farkı İşlemi'
                            WHEN 512 THEN 'Özel İşlem'
                            WHEN 514 THEN 'Açılış Fişi'
                            WHEN 570 THEN 'Kredi Kartı Fişi'
                            WHEN 661 THEN 'Çek Girişi'
                            WHEN 662  THEN 'Senet Girişi'
                            WHEN 663 THEN 'Çek Çıkış Cari Hesaba'--CSTRANS.CLACCREF
                            WHEN 664 THEN 'Senet Çıkış Cari Hesaba'
                            WHEN 720 THEN 'Gelen Havaleler'
                            WHEN 721 THEN 'Gönderilen Havaleler'
                            WHEN 728 THEN 'Banka Alınan Hizmet'
                            WHEN 729 THEN 'Banka Verilen Hizmet'
                            WHEN 1001 THEN 'Nakit Tahsilat'
                            WHEN 1002 THEN 'Nakit Ödeme'
                            WHEN 6103 THEN 'Borç Dekontu (Çek)'
                            WHEN 6104 THEN 'Alacak Dekontu (Çek)'
                        END [FIS_TURU],
                CTRNS.DOCODE [BELGE_NO],
                CTRNS.LINEEXP [SATIR_ACIKLAMASI],
                 
                CASE SIGN WHEN 0 THEN  ROUND(AMOUNT,2) ELSE 0 END BORC,
                CASE SIGN WHEN 1 THEN  ROUND(-1*AMOUNT,2) ELSE 0 END ALACAK,
                CASE SIGN WHEN 0 THEN  ROUND(AMOUNT,2) ELSE  ROUND(-1*AMOUNT,2) END TUTAR
                FROM LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CLFLINE CTRNS WITH (NOLOCK)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_PAYPLANS PAYPL WITH (NOLOCK)
                        ON (CTRNS.PAYDEFREF = PAYPL.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CLFICHE CLFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = CLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_INVOICE INVFC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = INVFC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CSROLL RLFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = RLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_EMFICHE GLFIC WITH (NOLOCK)
                        ON (CTRNS.ACCFICHEREF = GLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_CLCARD CLNTC WITH (NOLOCK)
                        ON (CTRNS.CLIENTREF = CLNTC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_ORFICHE ORFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = ORFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_PURCHOFFER POFFER WITH (NOLOCK)
                        ON (CTRNS.OFFERREF = POFFER.LOGICALREF) 
                WHERE  
                (CTRNS.TRCODE IN ( 31, 32, 33, 34, 36, 37, 38, 39, 43, 44, 56, 1, 2, 3, 4, 5, 6, 12, 14, 41, 42, 45, 46, 70,71, 72, 73, 20, 21, 24, 25, 28, 29, 30, 61, 62, 63, 64, 75, 81, 82 )) 
                AND CLNTC.CODE = @CustomerCode AND CTRNS.CANCELLED = 0
                ORDER BY CTRNS.DATE_,
                CASE WHEN CTRNS.TRCODE = 14 AND CTRNS.MODULENR = 5 THEN 0 ELSE 1 END,
                CASE WHEN CTRNS.MODULENR = 5 THEN CLFIC.TIME WHEN CTRNS.MODULENR = 4 THEN INVFC.TIME_ ELSE CTRNS.FTIME END,
                CLFIC.LOGICALREF 
                ) AS T) as Tab";
            string paging = "";
            List<string> filters = new List<string>();
            if (getCustomerExtractLogoRequest.Skip > 0 || getCustomerExtractLogoRequest.Take > 0) paging += $"Order by Tab.NR Offset {getCustomerExtractLogoRequest.Skip} Rows ";
            if (getCustomerExtractLogoRequest.Take > 0) paging += $"Fetch Next {getCustomerExtractLogoRequest.Take} Rows Only ";
            using (SqlConnection connection = new SqlConnection(logoSettingResponse.Data.ConnectionString))
            {
                SqlCommand command = new SqlCommand($"{query} {(filters.Any() ? "Where " + string.Join(" AND ", filters) : "")} {paging}", connection);
                connection.Open();
                var sqlResponse = await connection.QueryAsync<GetCustomerExtractLogoResponse>(command.CommandText, new { CustomerCode = getCustomerExtractLogoRequest.CustomerCode ?? "" });
                response.DataList = sqlResponse.ToList();
                response.Total = await GetCurrentExtractCountAsnyc(getCustomerExtractLogoRequest);
                response.FilteredTotal = await GetCurrentExtractFilteredCountAsnyc(getCustomerExtractLogoRequest);
                response.IsSuccessful = true;
                response.Message = "Cari hesap ekstresi başarıyla getirildi";
            }
        }
        catch (Exception ex)
        {
            response.Message = ex.Message;
        }
        return response;

    }
    public async Task<int> GetCurrentExtractCountAsnyc(GetCustomerExtractLogoRequest getCustomerExtractLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getCustomerExtractLogoRequest);
        int count = 0;
        try
        {
            string query = $@"SELECT COUNT(*) from (SELECT
                T.[CARI_HESAP_KODU] As CurrentCode,T.ACIKLAMA as CurrentDefination,T.TARIH As Date ,T.FIS_NO As FicheNo,T.FIS_TURU As FicheType,T.BELGE_NO as DocNo,T.SATIR_ACIKLAMASI As Defination,T.BORC As Debit,T.ALACAK As Credit ,
                ROUND((SUM(T.Tutar) OVER (ORDER BY NR)),2) AS Balance, T.NR
                FROM (
                SELECT  TOP 100 PERCENT
                ROW_NUMBER() OVER (ORDER BY (CTRNS.DATE_)) AS NR,
                CLNTC.CODE [CARI_HESAP_KODU],
                CLNTC.DEFINITION_ [ACIKLAMA],
                CTRNS.DATE_ TARIH,
                CTRNS.TRANNO [FIS_NO],
                 CASE ((CTRNS.MODULENR*100)+CTRNS.TRCODE)
                            WHEN 381 THEN 'Satış Siparişi'
                            WHEN 382 THEN 'Satınalma Siparişi'
                            WHEN 431 THEN 'Satın Alma Faturası'
                            WHEN 432 THEN 'Perakende Satış İade Faturası'
                            WHEN 433 THEN 'Toptan Satış İade Faturası'
                            WHEN 434 THEN 'Alınan Hizmet Faturası'
                            WHEN 435 THEN 'Alınan Proforma Faturası'
                            WHEN 436 THEN 'Alım İade Faturası'
                            WHEN 437 THEN 'Perakende Satış Faturası'
                            WHEN 438 THEN 'Toptan Satış Faturası'
                            WHEN 439 THEN 'Verilen Hizmet Faturası'
                            WHEN 440 THEN 'Verilen Proforma Faturası'
                            WHEN 441 THEN 'Verilen Vade Farkı Faturası'
                            WHEN 442 THEN 'Alınan Vade Farkı Faturası'
                            WHEN 443 THEN 'Alınan Fiyat Farkı Faturası'
                            WHEN 444 THEN 'Verilen Fiyat Farkı Faturası'
                            WHEN 456 THEN 'Müstahsil Makbuzu'
                            WHEN 501 THEN 'Nakit Tahsilat'
                            WHEN 502 THEN 'Nakit Ödeme'
                            WHEN 503 THEN 'Borç Dekontu'
                            WHEN 504 THEN 'Alacak Dekontu'
                            WHEN 505 THEN 'Virman İşlemi'
                            WHEN 506 THEN 'Kur Farkı İşlemi'
                            WHEN 512 THEN 'Özel İşlem'
                            WHEN 514 THEN 'Açılış Fişi'
                            WHEN 570 THEN 'Kredi Kartı Fişi'
                            WHEN 661 THEN 'Çek Girişi'
                            WHEN 662  THEN 'Senet Girişi'
                            WHEN 663 THEN 'Çek Çıkış Cari Hesaba'--CSTRANS.CLACCREF
                            WHEN 664 THEN 'Senet Çıkış Cari Hesaba'
                            WHEN 720 THEN 'Gelen Havaleler'
                            WHEN 721 THEN 'Gönderilen Havaleler'
                            WHEN 728 THEN 'Banka Alınan Hizmet'
                            WHEN 729 THEN 'Banka Verilen Hizmet'
                            WHEN 1001 THEN 'Nakit Tahsilat'
                            WHEN 1002 THEN 'Nakit Ödeme'
                            WHEN 6103 THEN 'Borç Dekontu (Çek)'
                            WHEN 6104 THEN 'Alacak Dekontu (Çek)'
                        END [FIS_TURU],
                CTRNS.DOCODE [BELGE_NO],
                CTRNS.LINEEXP [SATIR_ACIKLAMASI],
                 
                CASE SIGN WHEN 0 THEN  ROUND(AMOUNT,2) ELSE 0 END BORC,
                CASE SIGN WHEN 1 THEN  ROUND(-1*AMOUNT,2) ELSE 0 END ALACAK,
                CASE SIGN WHEN 0 THEN  ROUND(AMOUNT,2) ELSE  ROUND(-1*AMOUNT,2) END TUTAR
                FROM LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CLFLINE CTRNS WITH (NOLOCK)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_PAYPLANS PAYPL WITH (NOLOCK)
                        ON (CTRNS.PAYDEFREF = PAYPL.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CLFICHE CLFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = CLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_INVOICE INVFC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = INVFC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CSROLL RLFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = RLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_EMFICHE GLFIC WITH (NOLOCK)
                        ON (CTRNS.ACCFICHEREF = GLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_CLCARD CLNTC WITH (NOLOCK)
                        ON (CTRNS.CLIENTREF = CLNTC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_ORFICHE ORFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = ORFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_PURCHOFFER POFFER WITH (NOLOCK)
                        ON (CTRNS.OFFERREF = POFFER.LOGICALREF) 
                WHERE  
                (CTRNS.TRCODE IN ( 31, 32, 33, 34, 36, 37, 38, 39, 43, 44, 56, 1, 2, 3, 4, 5, 6, 12, 14, 41, 42, 45, 46, 70,71, 72, 73, 20, 21, 24, 25, 28, 29, 30, 61, 62, 63, 64, 75, 81, 82 )) 
                AND CLNTC.CODE = @CustomerCode
                ORDER BY CTRNS.DATE_,
                CASE WHEN CTRNS.TRCODE = 14 AND CTRNS.MODULENR = 5 THEN 0 ELSE 1 END,
                CASE WHEN CTRNS.MODULENR = 5 THEN CLFIC.TIME WHEN CTRNS.MODULENR = 4 THEN INVFC.TIME_ ELSE CTRNS.FTIME END,
                CLFIC.LOGICALREF 
                ) AS T) as Tab";
            using (SqlConnection connection = new SqlConnection(logoSettingResponse.Data.ConnectionString))
            {
                SqlCommand command = new SqlCommand($"{query}", connection);
                connection.Open();
                var sqlResponse = await connection.QuerySingleOrDefaultAsync<int>(command.CommandText, new { CustomerCode = getCustomerExtractLogoRequest.CustomerCode ?? "" });
                count = sqlResponse;
            }
        }
        catch (Exception ex)
        {
        }
        return count;

    }
    public async Task<int> GetCurrentExtractFilteredCountAsnyc(GetCustomerExtractLogoRequest getCustomerExtractLogoRequest)
    {
        var logoSettingResponse = GetDbSetting(getCustomerExtractLogoRequest);
        int count = 0;
        try
        {
            string query = $@"SELECT COUNT(*) from (SELECT
                T.[CARI_HESAP_KODU] As CurrentCode,T.ACIKLAMA as CurrentDefination,T.TARIH As Date ,T.FIS_NO As FicheNo,T.FIS_TURU As FicheType,T.BELGE_NO as DocNo,T.SATIR_ACIKLAMASI As Defination,T.BORC As Debit,T.ALACAK As Credit ,
                ROUND((SUM(T.Tutar) OVER (ORDER BY NR)),2) AS Balance, T.NR
                FROM (
                SELECT  TOP 100 PERCENT
                ROW_NUMBER() OVER (ORDER BY (CTRNS.DATE_)) AS NR,
                CLNTC.CODE [CARI_HESAP_KODU],
                CLNTC.DEFINITION_ [ACIKLAMA],
                CTRNS.DATE_ TARIH,
                CTRNS.TRANNO [FIS_NO],
                 CASE ((CTRNS.MODULENR*100)+CTRNS.TRCODE)
                            WHEN 381 THEN 'Satış Siparişi'
                            WHEN 382 THEN 'Satınalma Siparişi'
                            WHEN 431 THEN 'Satın Alma Faturası'
                            WHEN 432 THEN 'Perakende Satış İade Faturası'
                            WHEN 433 THEN 'Toptan Satış İade Faturası'
                            WHEN 434 THEN 'Alınan Hizmet Faturası'
                            WHEN 435 THEN 'Alınan Proforma Faturası'
                            WHEN 436 THEN 'Alım İade Faturası'
                            WHEN 437 THEN 'Perakende Satış Faturası'
                            WHEN 438 THEN 'Toptan Satış Faturası'
                            WHEN 439 THEN 'Verilen Hizmet Faturası'
                            WHEN 440 THEN 'Verilen Proforma Faturası'
                            WHEN 441 THEN 'Verilen Vade Farkı Faturası'
                            WHEN 442 THEN 'Alınan Vade Farkı Faturası'
                            WHEN 443 THEN 'Alınan Fiyat Farkı Faturası'
                            WHEN 444 THEN 'Verilen Fiyat Farkı Faturası'
                            WHEN 456 THEN 'Müstahsil Makbuzu'
                            WHEN 501 THEN 'Nakit Tahsilat'
                            WHEN 502 THEN 'Nakit Ödeme'
                            WHEN 503 THEN 'Borç Dekontu'
                            WHEN 504 THEN 'Alacak Dekontu'
                            WHEN 505 THEN 'Virman İşlemi'
                            WHEN 506 THEN 'Kur Farkı İşlemi'
                            WHEN 512 THEN 'Özel İşlem'
                            WHEN 514 THEN 'Açılış Fişi'
                            WHEN 570 THEN 'Kredi Kartı Fişi'
                            WHEN 661 THEN 'Çek Girişi'
                            WHEN 662  THEN 'Senet Girişi'
                            WHEN 663 THEN 'Çek Çıkış Cari Hesaba'--CSTRANS.CLACCREF
                            WHEN 664 THEN 'Senet Çıkış Cari Hesaba'
                            WHEN 720 THEN 'Gelen Havaleler'
                            WHEN 721 THEN 'Gönderilen Havaleler'
                            WHEN 728 THEN 'Banka Alınan Hizmet'
                            WHEN 729 THEN 'Banka Verilen Hizmet'
                            WHEN 1001 THEN 'Nakit Tahsilat'
                            WHEN 1002 THEN 'Nakit Ödeme'
                            WHEN 6103 THEN 'Borç Dekontu (Çek)'
                            WHEN 6104 THEN 'Alacak Dekontu (Çek)'
                        END [FIS_TURU],
                CTRNS.DOCODE [BELGE_NO],
                CTRNS.LINEEXP [SATIR_ACIKLAMASI],
                 
                CASE SIGN WHEN 0 THEN  ROUND(AMOUNT,2) ELSE 0 END BORC,
                CASE SIGN WHEN 1 THEN  ROUND(-1*AMOUNT,2) ELSE 0 END ALACAK,
                CASE SIGN WHEN 0 THEN  ROUND(AMOUNT,2) ELSE  ROUND(-1*AMOUNT,2) END TUTAR
                FROM LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CLFLINE CTRNS WITH (NOLOCK)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_PAYPLANS PAYPL WITH (NOLOCK)
                        ON (CTRNS.PAYDEFREF = PAYPL.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CLFICHE CLFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = CLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_INVOICE INVFC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = INVFC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_CSROLL RLFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = RLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_EMFICHE GLFIC WITH (NOLOCK)
                        ON (CTRNS.ACCFICHEREF = GLFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_CLCARD CLNTC WITH (NOLOCK)
                        ON (CTRNS.CLIENTREF = CLNTC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_{logoSettingResponse.Data.StrPeriodNr}_ORFICHE ORFIC WITH (NOLOCK)
                        ON (CTRNS.SOURCEFREF = ORFIC.LOGICALREF)
                    LEFT OUTER JOIN LG_{logoSettingResponse.Data.StrFirmNr}_PURCHOFFER POFFER WITH (NOLOCK)
                        ON (CTRNS.OFFERREF = POFFER.LOGICALREF) 
                WHERE  
                (CTRNS.TRCODE IN ( 31, 32, 33, 34, 36, 37, 38, 39, 43, 44, 56, 1, 2, 3, 4, 5, 6, 12, 14, 41, 42, 45, 46, 70,71, 72, 73, 20, 21, 24, 25, 28, 29, 30, 61, 62, 63, 64, 75, 81, 82 )) 
                AND CLNTC.CODE = @CustomerCode
                ORDER BY CTRNS.DATE_,
                CASE WHEN CTRNS.TRCODE = 14 AND CTRNS.MODULENR = 5 THEN 0 ELSE 1 END,
                CASE WHEN CTRNS.MODULENR = 5 THEN CLFIC.TIME WHEN CTRNS.MODULENR = 4 THEN INVFC.TIME_ ELSE CTRNS.FTIME END,
                CLFIC.LOGICALREF 
                ) AS T) as Tab";
            List<string> filters = new List<string>();
            using (SqlConnection connection = new SqlConnection(logoSettingResponse.Data.ConnectionString))
            {
                SqlCommand command = new SqlCommand($"{query} {(filters.Any() ? "Where " + string.Join(" AND ", filters) : "")} ", connection);
                connection.Open();
                var sqlResponse = await connection.QuerySingleOrDefaultAsync<int>(command.CommandText, new { CustomerCode = getCustomerExtractLogoRequest.CustomerCode ?? "" });
                count = sqlResponse;
            }
        }
        catch (Exception ex)
        {
        }
        return count;

    }
}
