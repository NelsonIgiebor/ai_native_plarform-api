
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Payment
{
    public class AddBankFicheLogoApiRequest
    {
        public int INTERNAL_REFERENCE { get; set; }
        public int DATA_REFERENCE { get; set; }
        public string DATE { get; set; }
        public string NUMBER { get; set; }
        public string AUXIL_CODE { get; set; }
        public string AUTH_CODE { get; set; }
        public int DIVISION { get; set; }
        public int DEPARTMENT { get; set; }
        public int TYPE { get; set; }
        public int GL_POSTED { get; set; }
        public int CANCELLED { get; set; }
        public int SIGN { get; set; }
        public decimal TOTAL_DEBIT { get; set; }
        public decimal TOTAL_CREDIT { get; set; }
        public string NOTES1 { get; set; }
        public string NOTES2 { get; set; }
        public string NOTES3 { get; set; }
        public string NOTES4 { get; set; }
        public string NOTES5 { get; set; }
        public int MIN_CREATED { get; set; }
        public int SEC_CREATED { get; set; }
        public int MODIFIED_BY { get; set; }
        public string DATE_MODIFIED { get; set; }
        public int HOUR_MODIFIED { get; set; }
        public int MIN_MODIFIED { get; set; }
        public int SEC_MODIFIED { get; set; }
        public decimal CURRSEL_TOTALS { get; set; }
        public decimal CURRSEL_DETAILS { get; set; }
        public int DATA_SITEID { get; set; }
        public decimal RC_TOTAL_DEBIT { get; set; }
        public decimal RC_TOTAL_CREDIT { get; set; }
        public AddBankFicheLinesLogoApiRequest TRANSACTIONS { get; set; }
    }
}
