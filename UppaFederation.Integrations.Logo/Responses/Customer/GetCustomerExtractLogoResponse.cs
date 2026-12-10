using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Customer
{
    public class GetCustomerExtractLogoResponse
    {
        public string CustomerCode { get; set; }
        public string CustomerDefination { get; set; }
        public DateTime Date { get; set; }
        public string FicheNo { get; set; }
        public string FicheType { get; set; }
        public string DocNo { get; set; }
        public string Defination { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public decimal Balance { get; set; }
    }
}
