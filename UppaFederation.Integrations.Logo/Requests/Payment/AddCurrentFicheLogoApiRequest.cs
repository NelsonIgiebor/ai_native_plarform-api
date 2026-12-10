using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Payment
{
    public class AddCurrentFicheLogoApiRequest
    {
        public int INTERNAL_REFERENCE { get; set; }
        public int DATA_REFERENCE { get; set; }
        public string NUMBER { get; set; }
        public string DATE { get; set; }
        public string DOC_NUMBER { get; set; }
        public long TIME { get; set; }
        public int TYPE { get; set; }
        public string AUXIL_CODE { get; set; }
        public string AUTH_CODE { get; set; }
        public int DIVISION { get; set; }
        public int DEPARTMENT { get; set; }
        public string NOTES1 { get; set; }
        public string NOTES2 { get; set; }
        public string NOTES3 { get; set; }
        public string NOTES4 { get; set; }
        public string NOTES5 { get; set; }
        public decimal TOTAL_DEBIT { get; set; }
        public decimal TOTAL_CREDIT { get; set; }
        public decimal RC_TOTAL_DEBIT { get; set; }
        public decimal RC_TOTAL_CREDIT { get; set; }
        public int CANCELLED { get; set; }
        public int CURRSEL_TOTALS { get; set; }
        public int CURRSEL_DETAIL { get; set; }
        public int STATUS { get; set; }
        public string ARP_CODE { get; set; }
        public string BANKACC_CODE { get; set; }
        public string SALESMAN_CODE { get; set; }
        public string AMOUNTSTRING { get; set; }
        public AddCurrentFicheLinesLogoApiRequest TRANSACTIONS { get; set; }
    }
}
