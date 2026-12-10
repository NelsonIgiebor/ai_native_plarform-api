using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Payment
{
    public class AddCurrentFicheLineLogoApiRequest
    {
        public int INTERNAL_REFERENCE { get; set; }
        public int DATA_REFERENCE { get; set; }
        public string ARP_CODE { get; set; }
        public string TRANNO { get; set; }
        public string DOC_NUMBER { get; set; }
        public decimal DEBIT { get; set; }
        public decimal CREDIT { get; set; }
        public decimal TC_XRATE { get; set; }
        public decimal TC_AMOUNT { get; set; }
        public decimal RC_XRATE { get; set; }
        public decimal RC_AMOUNT { get; set; }
        public string MONTH { get; set; }
        public string YEAR { get; set; }
        public string BANKACC_CODE { get; set; }
        public string SALESMAN_CODE { get; set; }
        public string PAYMENT_CODE { get; set; }
        public int AFFECT_RISK { get; set; }
        public int CANCELLED { get; set; }
        public int SOURCEFREF { get; set; }
        public int TRCODE { get; set; }
        public string AUXIL_CODE { get; set; }
        public AddCurrentFicheLinePaymentsLogoApiRequest PAYMENT_LIST { get; set; }
    }
}
