using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.PriceCard
{
    public class GetPriceCardLogoResponse
    {
        public string Code { get; set; }
        public long Id { get; set; }
        public decimal Price { get; set; }
        public bool TaxInclued { get; set; }
        public int Currency { get; set; }
    }
}
