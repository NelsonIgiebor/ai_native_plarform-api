using UppaFederation.Integrations.Logo.Requests.Base;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.PriceCard
{
    public class GetPriceCardLogoRequest : BaseLogoRequest
    {
        public string Code { get; set; }
        public long Id { get; set; }
        public decimal Price { get; set; }
        public bool TaxInclued { get; set; }
        public long ProductId { get; set; }
        public string ProductStockCode { get; set; }
    }
}
