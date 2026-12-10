using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Payment
{
    public class AddCurrentFicheLinePaymentLogoApiResponse
    {
        public string DATE { get; set; }
        public int MODULENR { get; set; }
        public int SIGN { get; set; }
        public int TRCODE { get; set; }
        public decimal TOTAL { get; set; }
        public string PROCDATE { get; set; }
        public int TRRATE { get; set; }
        public string DISCOUNT_DUEDATE { get; set; }
        public int DISCTRDELLIST { get; set; }
        public decimal REPORTRATE { get; set; }
        public int PAY_NO { get; set; }
        public int CANCELLED { get; set; }
    }
}
