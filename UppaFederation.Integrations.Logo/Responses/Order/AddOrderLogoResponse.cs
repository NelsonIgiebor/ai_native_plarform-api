using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Order
{
    public class AddOrderLogoResponse
    {
        public string CurrentCode { get; set; }
        public string CurrentInvoiceAddress { get; set; }
        public string SalesmanCode { get; set; }
        public int Division { get; set; }
        public string Number { get; set; }
        public string ShippingAddressCode { get; set; }
        public string ShippingAgentCode { get; set; }
        public string Note { get; set; }
        public decimal GrossTotal { get; set; }
        public decimal DiscountTotal { get; set; }
        public decimal VatTotal { get; set; }
        public decimal NetTotal { get; set; }
        /// <summary>Logo INTERNAL_REFERENCE of the created record.</summary>
        public long Id { get; set; }
    }
}
