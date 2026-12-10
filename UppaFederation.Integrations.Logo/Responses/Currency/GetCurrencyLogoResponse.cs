using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Currency
{
    public class GetCurrencyLogoResponse
    {
        public int LREF { get; set; }
        public int DATE_ { get; set; }
        public int CRTYPE { get; set; }
        public decimal RATES1 { get; set; }
        public decimal RATES2 { get; set; }
        public decimal RATES3 { get; set; }
        public decimal RATES4 { get; set; }
        public DateTime EDATE { get; set; }
        public string GLOBALID { get; set; }
        public int APPROVEDATE { get; set; }
        public int APPROVE { get; set; }
    }
}
