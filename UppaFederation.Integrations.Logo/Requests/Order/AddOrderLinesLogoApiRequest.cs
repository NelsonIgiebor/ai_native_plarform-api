using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Order
{
    public class AddOrderLinesLogoApiRequest
    {
        public List<AddOrderLineLogoApiRequest> items { get; set; }
    }
}
