using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Order
{
    public class AddOrderLogoRequest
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
        public DateTime Date { get; set; }
        public string DocNumber { get; set; }
        public string ShippingAddress { get; set; }
        public string PaymentMethodCode { get; set; }
        public List<AddOrderLineLogoRequest> OrderLines { get; set; }
    }
}
