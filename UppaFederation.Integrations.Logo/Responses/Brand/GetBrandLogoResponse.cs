using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Brand
{
    public class GetBrandLogoResponse
    {
        public DateTime CreatedAt { get; set; }
        public string IconUrl { get; set; }
        public string Code { get; set; }
        public long Id { get; set; }
        public string Name { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
