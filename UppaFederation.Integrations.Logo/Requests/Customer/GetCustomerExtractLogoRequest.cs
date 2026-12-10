using UppaFederation.Integrations.Logo.Requests.Base;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Customer
{
    public class GetCustomerExtractLogoRequest : BaseLogoRequest
    {
        public string CustomerCode { get; set; }
    }
}
