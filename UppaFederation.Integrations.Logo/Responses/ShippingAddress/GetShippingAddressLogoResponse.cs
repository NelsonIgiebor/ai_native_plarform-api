using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.ShippingAddress
{
    public class GetShippingAddressLogoResponse
    {
        public string Address { get; set; }
        public string City { get; set; }
        public string Code { get; set; }
        public long CustomerId { get; set; }
        public string District { get; set; }
        public long Id { get; set; }
        public string Neighborhood { get; set; }
        public string PhoneNumber { get; set; }
        public string Name { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool IsActive { get; set; }
    }
}
