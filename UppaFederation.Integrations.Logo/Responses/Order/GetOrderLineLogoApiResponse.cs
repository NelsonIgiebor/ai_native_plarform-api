using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Order
{
    public class GetOrderLineLogoApiResponse
    {
        public int TYPE { get; set; }
        public string MASTER_CODE { get; set; }
        public int DETAIL_LEVEL { get; set; }
        public int CALC_TYPE { get; set; }
        public string OHP_CODE1 { get; set; }
        public string GL_CODE1 { get; set; }
        public string GL_CODE2 { get; set; }
        public string OHP_CODE2 { get; set; }
        public string GL_CODE3 { get; set; }
        public string OHP_CODE3 { get; set; }
        public string GL_CODE4 { get; set; }
        public string OHP_CODE4 { get; set; }
        public string AUXIL_CODE { get; set; }
        public string DELVRY_CODE { get; set; }
        public decimal QUANTITY { get; set; }
        public decimal PRICE { get; set; }
        public decimal TOTAL { get; set; }
        public decimal QUANTITY_SHIPPED { get; set; }
        public decimal DISCOUNT_RATE { get; set; }
        public decimal COST_DISTR { get; set; }
        public decimal DISCOUNT_DISTR { get; set; }
        public decimal EXPENSE_DISTRB { get; set; }
        public decimal PROMOTION_DISTR { get; set; }
        public decimal VAT_RATE { get; set; }
        public decimal VAT_AMOUNT { get; set; }
        public decimal VAT_BASE { get; set; }
        public string TRANS_DESCRIPTION { get; set; }
        public string UNIT_CODE { get; set; }
        public decimal UNIT_CONV1 { get; set; }
        public decimal UNIT_CONV2 { get; set; }
        public decimal UNIT_CONV3 { get; set; }
        public decimal UNIT_CONV4 { get; set; }
        public decimal UNIT_CONV5 { get; set; }
        public decimal UNIT_CONV6 { get; set; }
        public decimal UNIT_CONV7 { get; set; }
        public decimal UNIT_CONV8 { get; set; }
        public int VAT_INCLUDED { get; set; }
        public int ORDER_CLOSED { get; set; }
        public int ORDER_RESERVE { get; set; }
        public decimal RESERVE_AMOUNT { get; set; }
        public string RESERVE_DATE { get; set; }
        public string DUE_DATE { get; set; }
        public int CURR_PRICE { get; set; }
        public decimal PC_PRICE { get; set; }
        public decimal RC_XRATE { get; set; }
        public string PAYMENT_CODE { get; set; }
        public int COMPOSITE { get; set; }
        public int SOURCE_WH { get; set; }
        public int SOURCE_COST_GRP { get; set; }
        public int DIVISION { get; set; }
        public int DEPARTMENT { get; set; }
        public decimal TOTAL_NET { get; set; }
        public int DATA_SITEID { get; set; }
        public int DATA_REFERENCE { get; set; }
        public int FACTORY { get; set; }
        public int NET_DSC_FLAG { get; set; }
        public decimal NET_DSC_RATE { get; set; }
        public decimal NET_DSC_AMOUNT { get; set; }
        public int PRODUCED { get; set; }
        public int INTERNAL_REFERENCE { get; set; }
        public int STOCKREF { get; set; }
        public int LINENO { get; set; }
        public string SALESMAN_CODE { get; set; }
    }
}
