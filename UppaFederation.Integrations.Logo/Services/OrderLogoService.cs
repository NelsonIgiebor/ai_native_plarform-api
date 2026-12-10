using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Order;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Order;
using Newtonsoft.Json;
using RestSharp; 

namespace UppaFederation.Integrations.Logo.Services;

public class OrderLogoService : BaseLogoService
{
    private readonly CustomerLogoService customerLogoService;

    public OrderLogoService(ILogoSettingProvider logoSettingProvider, CustomerLogoService customerLogoService) : base(logoSettingProvider)
    {
        this.customerLogoService = customerLogoService;
    }
    public async Task<BaseLogoResponse<AddOrderLogoResponse>> AddOrderAsync(AddOrderLogoRequest addOrderLogoRequest)
    {
        var orderResponse = new BaseLogoResponse<AddOrderLogoResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                var getCustomersResponse = await customerLogoService.GetCustomersAsync(new Requests.Customer.GetCustomerLogoRequest { Code = addOrderLogoRequest.CurrentCode });
                if (getCustomersResponse.IsSuccessful && getCustomersResponse.DataList != null && getCustomersResponse.DataList.Any())
                {
                    var getCustomerResponse = await customerLogoService.GetCustomerAsync(new Requests.Customer.GetCustomerLogoRequest { Id = getCustomersResponse.DataList.FirstOrDefault().Id });
                    if (getCustomerResponse.IsSuccessful)
                    {
                        AddOrderLogoApiRequest addOrderLogoApiRequest = new AddOrderLogoApiRequest();
                        addOrderLogoApiRequest.NUMBER = "~";
                        addOrderLogoApiRequest.DATE = DateTime.Now.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                        addOrderLogoApiRequest.TIME = PackTime();
                        addOrderLogoApiRequest.DOC_NUMBER = addOrderLogoApiRequest.NUMBER == "~" ? "" : addOrderLogoApiRequest.NUMBER;
                        addOrderLogoApiRequest.DOC_TRACK_NR = addOrderLogoRequest.DocNumber;
                        addOrderLogoApiRequest.AUXIL_CODE = "";
                        addOrderLogoApiRequest.AUTH_CODE = "";
                        addOrderLogoApiRequest.ARP_CODE = addOrderLogoRequest.CurrentCode;
                        addOrderLogoApiRequest.ARP_CODE_SHPM = "";
                        addOrderLogoApiRequest.SHIPLOC_CODE = addOrderLogoRequest.ShippingAddressCode ?? "";
                        addOrderLogoApiRequest.GL_CODE = "";
                        addOrderLogoApiRequest.OHP_CODE = "";
                        addOrderLogoApiRequest.SOURCE_WH = addOrderLogoRequest.OrderLines.FirstOrDefault().WareHouseNr;
                        addOrderLogoApiRequest.SOURCE_COST_GRP = 0;
                        addOrderLogoApiRequest.ADD_DISCOUNTS = 0;
                        addOrderLogoApiRequest.TOTAL_DISCOUNTS = 0;
                        addOrderLogoApiRequest.TOTAL_DISCOUNTED = 0;
                        addOrderLogoApiRequest.ADD_EXPENSES = 0;
                        addOrderLogoApiRequest.TOTAL_EXPENSES = 0;
                        addOrderLogoApiRequest.TOTAL_PROMOTIONS = 0;
                        addOrderLogoApiRequest.TOTAL_VAT = 0;
                        addOrderLogoApiRequest.TOTAL_GROSS = 0;
                        addOrderLogoApiRequest.TOTAL_NET = 0;
                        addOrderLogoApiRequest.RC_RATE = 0;
                        addOrderLogoApiRequest.RC_NET = 0;
                        addOrderLogoApiRequest.NOTES1 = !string.IsNullOrEmpty(addOrderLogoRequest.Note) ? (addOrderLogoRequest.Note.Length <= 50 ? addOrderLogoRequest.Note : addOrderLogoRequest.Note.Substring(0, 50)) : "";
                        addOrderLogoApiRequest.NOTES2 = !string.IsNullOrEmpty(addOrderLogoRequest.Note) ? (addOrderLogoRequest.Note.Length <= 100 ? addOrderLogoRequest.Note.Length > 50 ? addOrderLogoRequest.Note.Substring(50) : "" : addOrderLogoRequest.Note.Substring(50, 50)) : "";
                        addOrderLogoApiRequest.NOTES3 = !string.IsNullOrEmpty(addOrderLogoRequest.Note) ? (addOrderLogoRequest.Note.Length <= 150 ? addOrderLogoRequest.Note.Length > 100 ? addOrderLogoRequest.Note.Substring(100) : "" : addOrderLogoRequest.Note.Substring(100, 50)) : "";
                        addOrderLogoApiRequest.NOTES4 = !string.IsNullOrEmpty(addOrderLogoRequest.Note) ? (addOrderLogoRequest.Note.Length <= 200 ? addOrderLogoRequest.Note.Length > 150 ? addOrderLogoRequest.Note.Substring(150) : "" : addOrderLogoRequest.Note.Substring(150, 50)) : "";
                        addOrderLogoApiRequest.NOTES5 = !string.IsNullOrEmpty(addOrderLogoRequest.Note) ? (addOrderLogoRequest.Note.Length <= 250 ? addOrderLogoRequest.Note.Length > 200 ? addOrderLogoRequest.Note.Substring(200) : "" : addOrderLogoRequest.Note.Substring(200, 50)) : "";
                        addOrderLogoApiRequest.PAYMENT_CODE = addOrderLogoRequest.PaymentMethodCode;
                        addOrderLogoApiRequest.PAYDEFREF = 0;
                        addOrderLogoApiRequest.PRINT_COUNTER = 0;
                        addOrderLogoApiRequest.DIVISION = addOrderLogoRequest.Division;
                        addOrderLogoApiRequest.DEPARTMENT = 0;
                        addOrderLogoApiRequest.ORDER_STATUS = 4;
                        addOrderLogoApiRequest.CREATED_BY = 0;
                        addOrderLogoApiRequest.DATE_CREATED = DateTime.Now.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                        addOrderLogoApiRequest.HOUR_CREATED = DateTime.Now.Hour;
                        addOrderLogoApiRequest.MIN_CREATED = DateTime.Now.Minute;
                        addOrderLogoApiRequest.SEC_CREATED = DateTime.Now.Second;
                        addOrderLogoApiRequest.MODIFIED_BY = 0;
                        addOrderLogoApiRequest.DATE_MODIFIED = "";
                        addOrderLogoApiRequest.HOUR_MODIFIED = 0;
                        addOrderLogoApiRequest.MIN_MODIFIED = 0;
                        addOrderLogoApiRequest.SEC_MODIFIED = 0;
                        addOrderLogoApiRequest.SALESMAN_CODE = addOrderLogoRequest.SalesmanCode ?? "";
                        addOrderLogoApiRequest.SHIPMENT_TYPE = "Web";
                        addOrderLogoApiRequest.SHIPPING_AGENT = addOrderLogoRequest.ShippingAgentCode ?? "";
                        addOrderLogoApiRequest.CURRSEL_TOTALS = 1;
                        addOrderLogoApiRequest.CURRSEL_DETAILS = 0;
                        addOrderLogoApiRequest.TRADING_GROUP = "";
                        addOrderLogoApiRequest.DATA_SITEID = 0;
                        addOrderLogoApiRequest.DATA_REFERENCE = 0;
                        addOrderLogoApiRequest.FACTORY = 0;
                        addOrderLogoApiRequest.INTERNAL_REFERENCE = 0;
                        addOrderLogoApiRequest.AFFECT_RISK = 0;
                        addOrderLogoApiRequest.EINVOICE = getCustomerResponse.Data.ACCEPT_EINV == 1 ? 1 : 2;
                        addOrderLogoApiRequest.ITEXT = string.IsNullOrEmpty(addOrderLogoRequest.ShippingAddress) ? "" : addOrderLogoRequest.ShippingAddress;
                        //orderDto.EINVOICE_TYPE = 7;
                        //orderDto.EARCHIVEDETR_INTPAYMENTTYPE = 4;
                        //orderDto.EBOOK_DOCTYPE = 99;
                        addOrderLogoApiRequest.EARCHIVEDETR_INSTEADOFDESP = 1;
                        addOrderLogoApiRequest.EINVOICE_PROFILEID = getCustomerResponse.Data.PROFILE_ID;
                        addOrderLogoApiRequest.EARCHIVEDETR_INTSALESADDR = "";
                        if (getCustomerResponse.Data.ACCEPT_EINV != 1)
                        {
                            addOrderLogoApiRequest.EARCHIVEDETR_SENDMOD = 2;
                        }
                        addOrderLogoApiRequest.TRANSACTIONS = new AddOrderLinesLogoApiRequest();
                        addOrderLogoApiRequest.TRANSACTIONS.items = new List<AddOrderLineLogoApiRequest>();
                        foreach (var line in addOrderLogoRequest.OrderLines)
                        {
                            AddOrderLineLogoApiRequest addOrderLineLogoApiRequest = new AddOrderLineLogoApiRequest();
                            addOrderLineLogoApiRequest.TYPE = line.Type;
                            addOrderLineLogoApiRequest.MASTER_CODE = line.Type == 0 ? line.ProductCode : "";
                            addOrderLineLogoApiRequest.STOCKREF = 0;
                            addOrderLineLogoApiRequest.DETAIL_LEVEL = line.DetailLevel;
                            addOrderLineLogoApiRequest.CALC_TYPE = line.Type == 0 ? 0 : line.Type == 2 && line.Price > 0 ? 1 : line.Type == 2 && line.DiscountRate > 0 ? 0 : 0;
                            addOrderLineLogoApiRequest.OHP_CODE1 = "";
                            addOrderLineLogoApiRequest.GL_CODE1 = "";
                            addOrderLineLogoApiRequest.GL_CODE2 = "";
                            addOrderLineLogoApiRequest.OHP_CODE2 = "";
                            addOrderLineLogoApiRequest.GL_CODE3 = "";
                            addOrderLineLogoApiRequest.OHP_CODE3 = "";
                            addOrderLineLogoApiRequest.GL_CODE4 = "";
                            addOrderLineLogoApiRequest.OHP_CODE4 = "";
                            addOrderLineLogoApiRequest.AUXIL_CODE = "";
                            addOrderLineLogoApiRequest.DELVRY_CODE = "";
                            addOrderLineLogoApiRequest.QUANTITY = line.Quantity;
                            addOrderLineLogoApiRequest.PRICE = line.Type == 0 ? line.Price : 0;
                            addOrderLineLogoApiRequest.TOTAL = line.Type == 2 && line.Price > 0 ? line.Price : 0;
                            addOrderLineLogoApiRequest.QUANTITY_SHIPPED = 0;
                            addOrderLineLogoApiRequest.DISCOUNT_RATE = line.Type == 2 && line.DiscountRate > 0 ? line.DiscountRate : 0;
                            addOrderLineLogoApiRequest.COST_DISTR = 0;
                            addOrderLineLogoApiRequest.DISCOUNT_DISTR = 0;
                            addOrderLineLogoApiRequest.EXPENSE_DISTRB = 0;
                            addOrderLineLogoApiRequest.PROMOTION_DISTR = 0;
                            addOrderLineLogoApiRequest.VAT_RATE = line.VatRate;
                            addOrderLineLogoApiRequest.VAT_AMOUNT = 0;
                            addOrderLineLogoApiRequest.VAT_BASE = 0;
                            addOrderLineLogoApiRequest.TRANS_DESCRIPTION = !string.IsNullOrEmpty(line.Note) ? line.Note : "";
                            addOrderLineLogoApiRequest.UNIT_CODE = line.Type == 0 ? "ADET" : "";
                            addOrderLineLogoApiRequest.UNIT_CONV1 = line.Type == 0 ? 1 : 0;
                            addOrderLineLogoApiRequest.UNIT_CONV2 = line.Type == 0 ? 1 : 0;
                            addOrderLineLogoApiRequest.UNIT_CONV3 = 0;
                            addOrderLineLogoApiRequest.UNIT_CONV4 = 0;
                            addOrderLineLogoApiRequest.UNIT_CONV5 = 0;
                            addOrderLineLogoApiRequest.UNIT_CONV6 = 0;
                            addOrderLineLogoApiRequest.UNIT_CONV7 = 0;
                            addOrderLineLogoApiRequest.UNIT_CONV8 = 0;
                            addOrderLineLogoApiRequest.VAT_INCLUDED = 0;
                            addOrderLineLogoApiRequest.ORDER_CLOSED = 0;
                            addOrderLineLogoApiRequest.ORDER_RESERVE = line.Type == 0 ? 1 : 0;
                            addOrderLineLogoApiRequest.RESERVE_AMOUNT = line.Type == 0 ? line.Quantity : 0;
                            addOrderLineLogoApiRequest.RESERVE_DATE = line.Type == 0 ? DateTime.Now.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss") : "";
                            addOrderLineLogoApiRequest.DUE_DATE = DateTime.Now.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss");
                            addOrderLineLogoApiRequest.CURR_PRICE = 0;
                            addOrderLineLogoApiRequest.PC_PRICE = 0;
                            addOrderLineLogoApiRequest.RC_XRATE = 0;
                            addOrderLineLogoApiRequest.PAYMENT_CODE = "";
                            addOrderLineLogoApiRequest.COMPOSITE = 0;
                            addOrderLineLogoApiRequest.SOURCE_WH = line.WareHouseNr;
                            addOrderLineLogoApiRequest.SOURCE_COST_GRP = 0;
                            addOrderLineLogoApiRequest.DIVISION = addOrderLogoRequest.Division;
                            addOrderLineLogoApiRequest.DEPARTMENT = 0;
                            addOrderLineLogoApiRequest.TOTAL_NET = 0;
                            addOrderLineLogoApiRequest.DATA_SITEID = 0;
                            addOrderLineLogoApiRequest.DATA_REFERENCE = 0;
                            addOrderLineLogoApiRequest.FACTORY = 0;
                            addOrderLineLogoApiRequest.NET_DSC_FLAG = 0;
                            addOrderLineLogoApiRequest.NET_DSC_RATE = 0;
                            addOrderLineLogoApiRequest.NET_DSC_AMOUNT = 0;
                            addOrderLineLogoApiRequest.PRODUCED = 0;
                            addOrderLineLogoApiRequest.SALESMAN_CODE = addOrderLogoRequest.SalesmanCode ?? "";
                            addOrderLogoApiRequest.TRANSACTIONS.items.Add(addOrderLineLogoApiRequest);
                        }
                        RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl, TimeSpan.FromMilliseconds(300000));
                        var orderRequest = new RestRequest("/salesOrders", Method.Post);
                        orderRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                        orderRequest.AddJsonBody(addOrderLogoApiRequest);
                        var serviceResponse = await restClient.ExecuteAsync<AddOrderLogoApiResponse>(orderRequest);
                        if (serviceResponse.IsSuccessful)
                        {
                            var createdId = serviceResponse.Data.INTERNAL_REFERENCE;
                            // The record already exists in Logo at this point. A failing read-back must not turn this
                            // into an error: callers would retry and create a duplicate.
                            GetOrderLogoApiResponse? createdOrder = null;
                            try { createdOrder = (await GetOrderAsync(new GetOrderLogoRequest { Id = createdId })).Data; } catch { }
                            orderResponse.Data = new AddOrderLogoResponse();
                            orderResponse.Data.Id = createdId;
                            orderResponse.Data.Number = createdOrder?.NUMBER ?? serviceResponse.Data.NUMBER ?? addOrderLogoRequest.Number;
                            orderResponse.Data.CurrentCode = addOrderLogoRequest.CurrentCode;
                            orderResponse.Data.CurrentInvoiceAddress = addOrderLogoRequest.CurrentInvoiceAddress;
                            orderResponse.Data.DiscountTotal = addOrderLogoRequest.DiscountTotal;
                            orderResponse.Data.Division = addOrderLogoRequest.Division;
                            orderResponse.Data.GrossTotal = addOrderLogoRequest.GrossTotal;
                            orderResponse.Data.NetTotal = addOrderLogoRequest.NetTotal;
                            orderResponse.Data.Note = addOrderLogoRequest.Note;
                            orderResponse.Data.SalesmanCode = addOrderLogoRequest.SalesmanCode;
                            orderResponse.Data.ShippingAddressCode = addOrderLogoRequest.ShippingAddressCode;
                            orderResponse.Data.ShippingAgentCode = addOrderLogoRequest.ShippingAgentCode;
                            orderResponse.Data.VatTotal = addOrderLogoRequest.VatTotal;
                            orderResponse.IsSuccessful = true;
                            orderResponse.Message = "Sipariş başarıyla kaydedildi.";
                        }
                        else
                        {
                            var logoResponse = JsonConvert.DeserializeObject<BaseLogoApiResponse>(serviceResponse.Content);
                            orderResponse.Message = logoResponse.Error ?? "Sipariş eklenemedi.";
                        }
                    }
                    else
                    {
                        orderResponse.Message = getCustomerResponse.Message ?? "Cari getirilemedi.";
                    }
                }
                else
                {
                    orderResponse.Message = getCustomersResponse.Message ?? "Cari getirilemedi.";
                }
            }
            else
            {
                orderResponse.Message = logoSettingResponse.Message ?? "Token alınamadı.";
            }
        }
        catch (Exception ex)
        {
            orderResponse.Message = ex.Message;
        }
        return orderResponse;
    }
    public async Task<BaseLogoResponse<GetOrderLogoApiResponse>> GetOrderAsync(GetOrderLogoRequest getOrderLogoRequest)
    {
        var orderResponse = new BaseLogoResponse<GetOrderLogoApiResponse>();
        try
        {
            var logoSettingResponse = await GetLogoSettingAsync();
            if (logoSettingResponse.IsSuccessful)
            {
                RestClient restClient = CreateRestClient(logoSettingResponse.Data.ApiUrl);
                var orderRequest = new RestRequest($"/salesOrders/{getOrderLogoRequest.Id}", Method.Get);
                orderRequest.AddQueryParameter("expandLevel", "full");
                orderRequest.AddHeader("Authorization", $"Bearer {logoSettingResponse.Data.access_token}");
                var serviceResponse = await restClient.ExecuteAsync<GetOrderLogoApiResponse>(orderRequest);
                if (serviceResponse.IsSuccessful)
                {
                    orderResponse.Data = serviceResponse.Data;
                    orderResponse.IsSuccessful = true;
                    orderResponse.Message = "Sipariş başarıyla getirildi.";
                }
                else
                {
                    orderResponse.Message = serviceResponse.ErrorMessage ?? "Sipariş getirelemedi.";
                }
            }
            else
            {
                orderResponse.Message = orderResponse.Message ?? "Sipariş getirelemedi.";
            }
        }
        catch (Exception ex)
        {
            orderResponse.Message = ex.Message;
        }
        return orderResponse;
    }
}
