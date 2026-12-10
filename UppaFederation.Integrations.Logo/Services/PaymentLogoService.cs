using UppaFederation.Integrations.Logo.Providers; 
using UppaFederation.Integrations.Logo.Requests.Payment;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Payment; 
using Newtonsoft.Json;
using RestSharp; 

namespace UppaFederation.Integrations.Logo.Services;

public class PaymentLogoService : BaseLogoService
{

    public PaymentLogoService(ILogoSettingProvider logoSettingProvider) : base(logoSettingProvider)
    {
    }
    public async Task<BaseLogoResponse<AddBankFicheLogoResponse>> AddBankFicheAsync(AddBankFicheLogoRequest addBankFicheLogoRequest)
    {
        var logoSettingResponse = await GetLogoSettingAsync();
        var bankFicheResponse = new BaseLogoResponse<AddBankFicheLogoResponse>();
        try
        {
            if (logoSettingResponse.IsSuccessful)
            {
                AddBankFicheLogoApiRequest addBankFicheLogoApiRequest = new AddBankFicheLogoApiRequest();
                addBankFicheLogoApiRequest.DATE = addBankFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addBankFicheLogoApiRequest.NUMBER = "~";
                addBankFicheLogoApiRequest.AUXIL_CODE = "";
                addBankFicheLogoApiRequest.AUTH_CODE = "";
                addBankFicheLogoApiRequest.DEPARTMENT = 0;
                addBankFicheLogoApiRequest.DIVISION = addBankFicheLogoRequest.Division;
                addBankFicheLogoApiRequest.TYPE = addBankFicheLogoRequest.Type;
                addBankFicheLogoApiRequest.GL_POSTED = 0;
                addBankFicheLogoApiRequest.CANCELLED = 0;
                addBankFicheLogoApiRequest.SIGN = addBankFicheLogoRequest.Type == 3 ? 1 : 0;
                addBankFicheLogoApiRequest.TOTAL_CREDIT = 0;
                addBankFicheLogoApiRequest.TOTAL_DEBIT = 0;
                addBankFicheLogoApiRequest.NOTES1 = !string.IsNullOrEmpty(addBankFicheLogoRequest.Note) ? (addBankFicheLogoRequest.Note.Length <= 50 ? addBankFicheLogoRequest.Note : addBankFicheLogoRequest.Note.Substring(0, 50)) : "";
                addBankFicheLogoApiRequest.NOTES2 = !string.IsNullOrEmpty(addBankFicheLogoRequest.Note) ? (addBankFicheLogoRequest.Note.Length <= 100 ? addBankFicheLogoRequest.Note.Length > 50 ? addBankFicheLogoRequest.Note.Substring(50) : "" : addBankFicheLogoRequest.Note.Substring(50, 50)) : "";
                addBankFicheLogoApiRequest.NOTES3 = !string.IsNullOrEmpty(addBankFicheLogoRequest.Note) ? (addBankFicheLogoRequest.Note.Length <= 150 ? addBankFicheLogoRequest.Note.Length > 100 ? addBankFicheLogoRequest.Note.Substring(100) : "" : addBankFicheLogoRequest.Note.Substring(100, 50)) : "";
                addBankFicheLogoApiRequest.NOTES4 = !string.IsNullOrEmpty(addBankFicheLogoRequest.Note) ? (addBankFicheLogoRequest.Note.Length <= 200 ? addBankFicheLogoRequest.Note.Length > 150 ? addBankFicheLogoRequest.Note.Substring(150) : "" : addBankFicheLogoRequest.Note.Substring(150, 50)) : "";
                addBankFicheLogoApiRequest.NOTES5 = !string.IsNullOrEmpty(addBankFicheLogoRequest.Note) ? (addBankFicheLogoRequest.Note.Length <= 250 ? addBankFicheLogoRequest.Note.Length > 200 ? addBankFicheLogoRequest.Note.Substring(200) : "" : addBankFicheLogoRequest.Note.Substring(200, 50)) : "";
                addBankFicheLogoApiRequest.CURRSEL_TOTALS = 1;
                addBankFicheLogoApiRequest.DATE_MODIFIED = addBankFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addBankFicheLogoApiRequest.TRANSACTIONS = new AddBankFicheLinesLogoApiRequest();
                addBankFicheLogoApiRequest.TRANSACTIONS.items = new List<AddBankFicheLineLogoApiRequest>();
                AddBankFicheLineLogoApiRequest addBankFicheLineLogoApiRequest = new AddBankFicheLineLogoApiRequest();
                addBankFicheLineLogoApiRequest.TYPE = 1;
                addBankFicheLineLogoApiRequest.BANKACC_CODE = addBankFicheLogoRequest.BankAccountCode;
                addBankFicheLineLogoApiRequest.ARP_CODE = addBankFicheLogoRequest.CustomerCode;
                addBankFicheLineLogoApiRequest.GL_CODE1 = "";
                addBankFicheLineLogoApiRequest.OHP_CODE1 = "";
                addBankFicheLineLogoApiRequest.GL_CODE2 = "";
                addBankFicheLineLogoApiRequest.OHP_CODE2 = "";
                addBankFicheLineLogoApiRequest.AUXIL_CODE = "";
                addBankFicheLineLogoApiRequest.DOC_NUMBER = "";
                addBankFicheLineLogoApiRequest.DESCRIPTION = addBankFicheLogoRequest.Note ?? "";
                addBankFicheLineLogoApiRequest.CURR_TRANS = 0;
                addBankFicheLineLogoApiRequest.DEBIT = addBankFicheLogoRequest.Type == 3 ? addBankFicheLogoRequest.Total : 0;
                addBankFicheLineLogoApiRequest.CREDIT = addBankFicheLogoRequest.Type == 4 ? addBankFicheLogoRequest.Total : 0;
                addBankFicheLineLogoApiRequest.TC_AMOUNT = addBankFicheLogoRequest.Total;
                addBankFicheLineLogoApiRequest.TC_XRATE = 1;
                addBankFicheLineLogoApiRequest.RC_AMOUNT = 0;
                addBankFicheLineLogoApiRequest.RC_XRATE = 0;
                addBankFicheLineLogoApiRequest.ARP_BNKDIV_NR = "";
                addBankFicheLineLogoApiRequest.ARP_BNKACCOUNT_NR = "";
                addBankFicheLineLogoApiRequest.BNK_TRACKING_NR = "";
                addBankFicheLineLogoApiRequest.BANK_PROC_TYPE = 2;
                addBankFicheLineLogoApiRequest.TRN_STATE = 0;
                addBankFicheLineLogoApiRequest.TRADING_GRP = "";
                addBankFicheLineLogoApiRequest.CURRSEL_TRANS = 0;
                addBankFicheLineLogoApiRequest.DISCOUNTED = 0;
                addBankFicheLineLogoApiRequest.DISCOUNT_RATE = 0;
                addBankFicheLineLogoApiRequest.VAT_RATE = 0;
                addBankFicheLogoApiRequest.DATE_MODIFIED = addBankFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addBankFicheLineLogoApiRequest.DUE_DATE = addBankFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addBankFicheLogoApiRequest.TRANSACTIONS.items.Add(addBankFicheLineLogoApiRequest);
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var bankFicheRequest = new RestRequest("/bankSlips", Method.Post);
                bankFicheRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                bankFicheRequest.AddJsonBody(addBankFicheLogoApiRequest);
                var serviceResponse = await restClient.ExecuteAsync<AddBankFicheLogoApiResponse>(bankFicheRequest);
                if (serviceResponse.IsSuccessful)
                {
                    var createdId = serviceResponse.Data.INTERNAL_REFERENCE;
                    // The record already exists in Logo at this point. A failing read-back must not turn this
                    // into an error: callers would retry and create a duplicate.
                    GetBankFicheLogoApiResponse? createdFiche = null;
                    try { createdFiche = (await GetBankFicheAsync(new GetBankFicheLogoRequest { Id = createdId })).Data; } catch { }
                    bankFicheResponse.Data = new AddBankFicheLogoResponse();
                    bankFicheResponse.Data.Id = createdId;
                    bankFicheResponse.Data.Code = string.IsNullOrEmpty(createdFiche?.NUMBER) ? createdId.ToString() : createdFiche.NUMBER;
                    bankFicheResponse.Data.Total = addBankFicheLogoRequest.Total;
                    bankFicheResponse.Data.CustomerCode = addBankFicheLogoRequest.CustomerCode;
                    bankFicheResponse.Data.BankAccountCode = addBankFicheLogoRequest.BankAccountCode;
                    bankFicheResponse.Data.Division = addBankFicheLogoRequest.Division;
                    bankFicheResponse.Data.Type = addBankFicheLogoRequest.Type;
                    bankFicheResponse.IsSuccessful = true;
                    bankFicheResponse.Message = "Banka Fişi başarıyla kaydedildi.";
                }
                else
                {
                    var logoResponse = JsonConvert.DeserializeObject<BaseLogoApiResponse>(serviceResponse.Content);
                    bankFicheResponse.Message = logoResponse.Error ?? "Banka fişi eklenemedi.";
                }
            }
            else
            {
                bankFicheResponse.Message = logoSettingResponse.Message ?? "Banka fişi Eklenemedi.";
            }

        }
        catch (Exception ex)
        {
            bankFicheResponse.Message = ex.Message;
        }
        return bankFicheResponse;
    }
    public async Task<BaseLogoResponse<GetBankFicheLogoApiResponse>> GetBankFicheAsync(GetBankFicheLogoRequest getBankFicheLogoRequest)
    {
        var bankFicheLineResponse = new BaseLogoResponse<GetBankFicheLogoApiResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var bankFicheRequest = new RestRequest($"/bankSlips/{getBankFicheLogoRequest.Id}", Method.Get);
                bankFicheRequest.AddQueryParameter("expandLevel", "full");
                bankFicheRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                var serviceResponse = await restClient.ExecuteAsync<GetBankFicheLogoApiResponse>(bankFicheRequest);
                if (serviceResponse.IsSuccessful)
                {
                    bankFicheLineResponse.Data = serviceResponse.Data;
                    bankFicheLineResponse.IsSuccessful = true;
                    bankFicheLineResponse.Message = "Banka fişi başarıyla getirildi.";
                }
                else
                {
                    bankFicheLineResponse.Message = serviceResponse.ErrorMessage ?? "Banka fişi getirelemedi.";
                }
            }
            else
            {
                bankFicheLineResponse.Message = logoSettingResponse.Message ?? "Banka fişi getirelemedi.";
            }
        }
        catch (Exception ex)
        {
            bankFicheLineResponse.Message = ex.Message;
        }
        return bankFicheLineResponse;
    }
    public async Task<BaseLogoResponse<AddCurrentFicheLogoResponse>> AddCurrentFicheAsync(AddCurrentFicheLogoRequest addCurrentFicheLogoRequest)
    {
        var currentFicheResponse = new BaseLogoResponse<AddCurrentFicheLogoResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                AddCurrentFicheLogoApiRequest addCurrentFicheLogoApiRequest = new AddCurrentFicheLogoApiRequest();
                addCurrentFicheLogoApiRequest.NUMBER = "~";
                addCurrentFicheLogoApiRequest.DATE = addCurrentFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addCurrentFicheLogoApiRequest.TIME = PackTime();
                addCurrentFicheLogoApiRequest.BANKACC_CODE = addCurrentFicheLogoRequest.BankAccountCode;
                addCurrentFicheLogoApiRequest.ARP_CODE = addCurrentFicheLogoRequest.CurrentCode;
                addCurrentFicheLogoApiRequest.DIVISION = addCurrentFicheLogoRequest.Division;
                addCurrentFicheLogoApiRequest.DOC_NUMBER = "";
                addCurrentFicheLogoApiRequest.TYPE = addCurrentFicheLogoRequest.Type;
                addCurrentFicheLogoApiRequest.AUXIL_CODE = addCurrentFicheLogoRequest.AuxilCode;
                addCurrentFicheLogoApiRequest.AUTH_CODE = "";
                addCurrentFicheLogoApiRequest.DEPARTMENT = 0;
                addCurrentFicheLogoApiRequest.NOTES1 = !string.IsNullOrEmpty(addCurrentFicheLogoRequest.Note) ? (addCurrentFicheLogoRequest.Note.Length <= 50 ? addCurrentFicheLogoRequest.Note : addCurrentFicheLogoRequest.Note.Substring(0, 50)) : "";
                addCurrentFicheLogoApiRequest.NOTES2 = !string.IsNullOrEmpty(addCurrentFicheLogoRequest.Note) ? (addCurrentFicheLogoRequest.Note.Length <= 100 ? addCurrentFicheLogoRequest.Note.Length > 50 ? addCurrentFicheLogoRequest.Note.Substring(50) : "" : addCurrentFicheLogoRequest.Note.Substring(50, 50)) : "";
                addCurrentFicheLogoApiRequest.NOTES3 = !string.IsNullOrEmpty(addCurrentFicheLogoRequest.Note) ? (addCurrentFicheLogoRequest.Note.Length <= 150 ? addCurrentFicheLogoRequest.Note.Length > 100 ? addCurrentFicheLogoRequest.Note.Substring(100) : "" : addCurrentFicheLogoRequest.Note.Substring(100, 50)) : "";
                addCurrentFicheLogoApiRequest.NOTES4 = !string.IsNullOrEmpty(addCurrentFicheLogoRequest.Note) ? (addCurrentFicheLogoRequest.Note.Length <= 200 ? addCurrentFicheLogoRequest.Note.Length > 150 ? addCurrentFicheLogoRequest.Note.Substring(150) : "" : addCurrentFicheLogoRequest.Note.Substring(150, 50)) : "";
                addCurrentFicheLogoApiRequest.NOTES5 = !string.IsNullOrEmpty(addCurrentFicheLogoRequest.Note) ? (addCurrentFicheLogoRequest.Note.Length <= 250 ? addCurrentFicheLogoRequest.Note.Length > 200 ? addCurrentFicheLogoRequest.Note.Substring(200) : "" : addCurrentFicheLogoRequest.Note.Substring(200, 50)) : "";
                addCurrentFicheLogoApiRequest.TOTAL_CREDIT = addCurrentFicheLogoRequest.Type == 70 ? addCurrentFicheLogoRequest.Total : 0;
                addCurrentFicheLogoApiRequest.TOTAL_DEBIT = addCurrentFicheLogoRequest.Type != 70 ? addCurrentFicheLogoRequest.Total : 0;
                addCurrentFicheLogoApiRequest.RC_TOTAL_DEBIT = 0;
                addCurrentFicheLogoApiRequest.RC_TOTAL_CREDIT = 0;
                addCurrentFicheLogoApiRequest.CANCELLED = 0;
                addCurrentFicheLogoApiRequest.CURRSEL_DETAIL = 0;
                addCurrentFicheLogoApiRequest.CURRSEL_TOTALS = 1;
                addCurrentFicheLogoApiRequest.STATUS = 0;
                addCurrentFicheLogoApiRequest.SALESMAN_CODE = "";
                addCurrentFicheLogoApiRequest.TRANSACTIONS = new AddCurrentFicheLinesLogoApiRequest();
                addCurrentFicheLogoApiRequest.TRANSACTIONS.items = new List<AddCurrentFicheLineLogoApiRequest>();
                AddCurrentFicheLineLogoApiRequest addCurrentFicheLineLogoApiRequest = new AddCurrentFicheLineLogoApiRequest();
                addCurrentFicheLineLogoApiRequest.ARP_CODE = addCurrentFicheLogoRequest.CurrentCode;
                addCurrentFicheLineLogoApiRequest.TRANNO = "~";
                addCurrentFicheLineLogoApiRequest.AFFECT_RISK = 0;
                addCurrentFicheLineLogoApiRequest.DOC_NUMBER = "";
                addCurrentFicheLineLogoApiRequest.DEBIT = addCurrentFicheLogoRequest.Type != 70 ? addCurrentFicheLogoRequest.Total : 0;
                addCurrentFicheLineLogoApiRequest.CREDIT = addCurrentFicheLogoRequest.Type == 70 ? addCurrentFicheLogoRequest.Total : 0;
                addCurrentFicheLineLogoApiRequest.TC_AMOUNT = addCurrentFicheLogoRequest.Total;
                addCurrentFicheLineLogoApiRequest.TC_XRATE = 1;
                addCurrentFicheLineLogoApiRequest.RC_AMOUNT = 0;
                addCurrentFicheLineLogoApiRequest.RC_XRATE = 0;
                addCurrentFicheLineLogoApiRequest.MONTH = DateTime.Now.Month.ToString();
                addCurrentFicheLineLogoApiRequest.YEAR = DateTime.Now.Year.ToString();
                addCurrentFicheLineLogoApiRequest.BANKACC_CODE = addCurrentFicheLogoRequest.BankAccountCode;
                addCurrentFicheLineLogoApiRequest.PAYMENT_CODE = addCurrentFicheLogoRequest.Type == 70 ? addCurrentFicheLogoRequest.PaymentCode : "";
                addCurrentFicheLineLogoApiRequest.SALESMAN_CODE = "";
                addCurrentFicheLineLogoApiRequest.PAYMENT_LIST = new AddCurrentFicheLinePaymentsLogoApiRequest();
                addCurrentFicheLineLogoApiRequest.PAYMENT_LIST.items = new List<AddCurrentFicheLinePaymentLogoApiRequest>();
                AddCurrentFicheLinePaymentLogoApiRequest addCurrentFicheLinePaymentLogoApiRequest = new AddCurrentFicheLinePaymentLogoApiRequest();
                addCurrentFicheLinePaymentLogoApiRequest.DATE = addCurrentFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addCurrentFicheLinePaymentLogoApiRequest.DISCOUNT_DUEDATE = addCurrentFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addCurrentFicheLinePaymentLogoApiRequest.DISCTRDELLIST = 0;
                addCurrentFicheLinePaymentLogoApiRequest.MODULENR = 5;
                addCurrentFicheLinePaymentLogoApiRequest.PROCDATE = addCurrentFicheLogoRequest.Date.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                addCurrentFicheLinePaymentLogoApiRequest.SIGN = addCurrentFicheLogoRequest.Type == 70 ? 1 : 0;
                addCurrentFicheLinePaymentLogoApiRequest.TOTAL = addCurrentFicheLogoRequest.Total;
                addCurrentFicheLinePaymentLogoApiRequest.TRCODE = addCurrentFicheLogoRequest.Type;
                addCurrentFicheLinePaymentLogoApiRequest.TRRATE = 1;
                addCurrentFicheLinePaymentLogoApiRequest.PAY_NO = 0;
                addCurrentFicheLinePaymentLogoApiRequest.REPORTRATE = 0;
                addCurrentFicheLinePaymentLogoApiRequest.CANCELLED = 0;
                addCurrentFicheLineLogoApiRequest.PAYMENT_LIST.items.Add(addCurrentFicheLinePaymentLogoApiRequest);
                addCurrentFicheLogoApiRequest.TRANSACTIONS.items.Add(addCurrentFicheLineLogoApiRequest);
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var currentFicheRequest = new RestRequest("/ArpSlips", Method.Post);
                currentFicheRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                currentFicheRequest.AddJsonBody(addCurrentFicheLogoApiRequest);
                var serviceResponse = await restClient.ExecuteAsync<AddCurrentFicheLogoApiResponse>(currentFicheRequest);
                if (serviceResponse.IsSuccessful)
                {
                    var createdId = serviceResponse.Data.INTERNAL_REFERENCE;
                    // The record already exists in Logo at this point. A failing read-back must not turn this
                    // into an error: callers would retry and create a duplicate.
                    GetCurrentFicheLogoApiResponse? createdFiche = null;
                    try { createdFiche = (await GetCurrentFicheAsync(new GetCurrentFicheLogoRequest { Id = createdId })).Data; } catch { }
                    currentFicheResponse.Data = new AddCurrentFicheLogoResponse();
                    currentFicheResponse.Data.Id = createdId;
                    currentFicheResponse.Data.Code = string.IsNullOrEmpty(createdFiche?.NUMBER) ? createdId.ToString() : createdFiche.NUMBER;
                    currentFicheResponse.Data.AuxilCode = addCurrentFicheLogoRequest.AuxilCode;
                    currentFicheResponse.Data.BankAccountCode = addCurrentFicheLogoRequest.BankAccountCode;
                    currentFicheResponse.Data.CurrentCode = addCurrentFicheLogoRequest.CurrentCode;
                    currentFicheResponse.Data.Date = addCurrentFicheLogoRequest.Date;
                    currentFicheResponse.Data.Division = addCurrentFicheLogoRequest.Division;
                    currentFicheResponse.Data.Note = addCurrentFicheLogoRequest.Note;
                    currentFicheResponse.Data.PaymentCode = addCurrentFicheLogoRequest.PaymentCode;
                    currentFicheResponse.Data.ReturnCode = addCurrentFicheLogoRequest.ReturnCode;
                    currentFicheResponse.Data.Total = addCurrentFicheLogoRequest.Total;
                    currentFicheResponse.Data.Type = addCurrentFicheLogoRequest.Type;
                    currentFicheResponse.IsSuccessful = true;
                    currentFicheResponse.Message = "Kredi Kartı Fişi başarıyla kaydedildi.";
                }
                else
                {
                    var logoResponse = JsonConvert.DeserializeObject<BaseLogoApiResponse>(serviceResponse.Content);
                    currentFicheResponse.Message = logoResponse.Error ?? "Kredi Kartı fişi eklenemedi.";
                }
            }
            else
            {
                currentFicheResponse.Message = logoSettingResponse.Message ?? "Kredi fişi Eklenemedi.";
            }
        }
        catch (Exception ex)
        {
            currentFicheResponse.Message = ex.Message;
        }
        return currentFicheResponse;
    }
    public async Task<BaseLogoResponse<GetCurrentFicheLogoApiResponse>> GetCurrentFicheAsync(GetCurrentFicheLogoRequest getCurrentFicheLogoRequest)
    {
        var response = new BaseLogoResponse<GetCurrentFicheLogoApiResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var currentFicheRequest = new RestRequest($"/arpSlips/{getCurrentFicheLogoRequest.Id}", Method.Get);
                currentFicheRequest.AddQueryParameter("expandLevel", "full");
                currentFicheRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                var serviceResponse = await restClient.ExecuteAsync<GetCurrentFicheLogoApiResponse>(currentFicheRequest);
                if (serviceResponse.IsSuccessful)
                {
                    response.Data = serviceResponse.Data;
                    response.IsSuccessful = true;
                    response.Message = "Cari fişi başarıyla getirildi.";
                }
                else
                {
                    response.Message = serviceResponse.ErrorMessage ?? "Cari fişi getirelemedi.";
                }
            }
            else
            {
                response.Message = logoSettingResponse.Message ?? "Cari fişi getirelemedi.";
            }
        }
        catch (Exception ex)
        {
            response.Message = ex.Message;
        }
        return response;
    }
    
}
