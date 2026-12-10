using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Order
{
    public class AddOrderLogoApiResponse
    {
        public string NUMBER { get; set; }
        public string DOC_TRACK_NR { get; set; }
        public string DATE { get; set; }
        public long TIME { get; set; }
        public string DOC_NUMBER { get; set; }
        public string AUXIL_CODE { get; set; }
        public string AUTH_CODE { get; set; }
        public string ARP_CODE { get; set; }
        public string ARP_CODE_SHPM { get; set; }
        public string SHIPLOC_CODE { get; set; }
        public string GL_CODE { get; set; }
        public string OHP_CODE { get; set; }
        public int SOURCE_WH { get; set; }
        public int SOURCE_COST_GRP { get; set; }
        public decimal ADD_DISCOUNTS { get; set; }
        public decimal TOTAL_DISCOUNTS { get; set; }
        public decimal TOTAL_DISCOUNTED { get; set; }
        public decimal ADD_EXPENSES { get; set; }
        public decimal TOTAL_EXPENSES { get; set; }
        public decimal TOTAL_PROMOTIONS { get; set; }
        public decimal TOTAL_VAT { get; set; }
        public decimal TOTAL_GROSS { get; set; }
        public decimal TOTAL_NET { get; set; }
        public decimal RC_RATE { get; set; }
        public decimal RC_NET { get; set; }
        public string NOTES1 { get; set; }
        public string NOTES2 { get; set; }
        public string NOTES3 { get; set; }
        public string NOTES4 { get; set; }
        public string NOTES5 { get; set; }
        public string PAYMENT_CODE { get; set; }
        public int PAYDEFREF { get; set; }
        public int PRINT_COUNTER { get; set; }
        public int DIVISION { get; set; }
        public int DEPARTMENT { get; set; }
        public int ORDER_STATUS { get; set; }
        public int CREATED_BY { get; set; }
        public string DATE_CREATED { get; set; }
        public int HOUR_CREATED { get; set; }
        public int MIN_CREATED { get; set; }
        public int SEC_CREATED { get; set; }
        public int MODIFIED_BY { get; set; }
        public string DATE_MODIFIED { get; set; }
        public int HOUR_MODIFIED { get; set; }
        public int MIN_MODIFIED { get; set; }
        public int SEC_MODIFIED { get; set; }
        public string SALESMAN_CODE { get; set; }
        public string SHIPMENT_TYPE { get; set; }
        public string SHIPPING_AGENT { get; set; }
        public int CURRSEL_TOTALS { get; set; }
        public int CURRSEL_DETAILS { get; set; }
        public string TRADING_GROUP { get; set; }
        public int DATA_SITEID { get; set; }
        public int CANCELLED { get; set; }
        public int DATA_REFERENCE { get; set; }
        public int FACTORY { get; set; }
        public int INTERNAL_REFERENCE { get; set; }
        public int AFFECT_RISK { get; set; }
        public int CLIENTREF { get; set; }
        public int EINVOICE { get; set; }
        public int EARCHIVEDETR_SENDMOD { get; set; }
        public string EARCHIVEDETR_INTSALESADDR { get; set; }
        public int EINVOICE_TYPE { get; set; }
        public int EINVOICE_PROFILEID { get; set; }
        public string EARCHIVEDETR_INTPAYMENTDATE { get; set; }
        public string ITEXT { get; set; }
        public int EARCHIVEDETR_INSTEADOFDESP { get; set; }
        //public int EARCHIVEDETR_INTPAYMENTTYPE { get; set; }
        //public int EBOOK_DOCTYPE { get; set; }
        public AddOrderLinesLogoApiResponse TRANSACTIONS { get; set; }
    }
}
