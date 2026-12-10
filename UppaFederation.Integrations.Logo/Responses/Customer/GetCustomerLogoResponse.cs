using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Customer
{
    public class GetCustomerLogoResponse
    {
        public string Address { get; set; }

        public string City { get; set; }

        public string Code { get; set; }

        public string District { get; set; }

        public long Id { get; set; }

        public string Name { get; set; }

        public string Neighborhood { get; set; }

        public string PhoneNumber { get; set; }

        public string Surname { get; set; }

        public string TaxNumber { get; set; }

        public string TaxOffice { get; set; }

        public string TCKN { get; set; }

        public string Tittle { get; set; }
        public int Type { get; set; }
        public decimal RiskLimit { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public bool IsActive { get; set; }
    }
}
