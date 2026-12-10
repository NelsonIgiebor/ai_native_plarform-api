using UppaFederation.Integrations.Logo.Requests.Base;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Brand
{
    public class GetBrandLogoRequest : BaseLogoRequest
    {
        public DateTime? CreatedAt { get; set; }
        public string Code { get; set; }
        public string IconUrl { get; set; }
        public long Id { get; set; }
        public string Name { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}
