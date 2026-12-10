using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Payment
{
    public class AddBankFicheLineLogoApiResponse
    {
        public int TYPE { get; set; }
        public string BANKACC_CODE { get; set; }
        public string ARP_CODE { get; set; }
        public string GL_CODE1 { get; set; }
        public string OHP_CODE1 { get; set; }
        public string GL_CODE2 { get; set; }
        public string OHP_CODE2 { get; set; }
        public string AUXIL_CODE { get; set; }
        public string DOC_NUMBER { get; set; }
        public string DESCRIPTION { get; set; }
        public int CURR_TRANS { get; set; }
        public decimal DEBIT { get; set; }
        public decimal CREDIT { get; set; }
        public decimal TC_XRATE { get; set; }
        public decimal TC_AMOUNT { get; set; }
        public decimal RC_XRATE { get; set; }
        public decimal RC_AMOUNT { get; set; }
        public string ARP_BNKDIV_NR { get; set; }
        public string ARP_BNKACCOUNT_NR { get; set; }
        public string BNK_TRACKING_NR { get; set; }
        public int BANK_PROC_TYPE { get; set; }
        public int TRN_STATE { get; set; }
        public string TRADING_GRP { get; set; }
        public int CURRSEL_TRANS { get; set; }
        public int DISCOUNTED { get; set; }
        public decimal DISCOUNT_RATE { get; set; }
        public decimal VAT_RATE { get; set; }
        public string DUE_DATE { get; set; }
        public int DATA_REFERENCE { get; set; }
        public int INTERNAL_REFERENCE { get; set; }
        public int SOURCEFREF { get; set; }
        public int CANCELLED { get; set; }
    }
}
