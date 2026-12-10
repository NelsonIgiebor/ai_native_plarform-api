using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Payment
{
    public class AddBankFicheLogoResponse
    {
        public string CustomerCode { get; set; }
        public string BankAccountCode { get; set; }
        public decimal Total { get; set; }
        public string Note { get; set; }
        public int Division { get; set; }
        public int Type { get; set; }
        public string Code { get; set; }
        /// <summary>Logo INTERNAL_REFERENCE of the created record.</summary>
        public long Id { get; set; }
    }
}
