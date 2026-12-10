using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Order
{
    public class GetOrderLinesLogoApiResponse
    {
        public List<GetOrderLineLogoApiResponse> items { get; set; }
    }
}
