using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Order
{
    public class AddOrderLineLogoRequest
    {
        public string ProductCode { get; set; }
        public decimal Quantity { get; set; }
        public int WareHouseNr { get; set; }
        public int Type { get; set; }
        public decimal VatRate { get; set; }
        public decimal ShippedQuantity { get; set; }
        public int IsClosed { get; set; }
        public DateTime DueDate { get; set; }
        public decimal Price { get; set; }
        public decimal Total { get; set; }
        public int DetailLevel { get; set; }
        public decimal DiscountRate { get; set; }
        public string Note { get; set; }
    }
}
