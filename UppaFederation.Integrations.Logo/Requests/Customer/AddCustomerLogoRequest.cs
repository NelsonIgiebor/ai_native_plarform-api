using UppaFederation.Integrations.Logo.Requests.Base;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace UppaFederation.Integrations.Logo.Requests.Customer
{
    public class AddCustomerLogoRequest : BaseLogoRequest
    {
        public string Address { get; set; }
        public string City { get; set; }
        public string Code { get; set; }
        public string District { get; set; }
        public string Name { get; set; }
        public string Neighborhood { get; set; }
        public string PhoneNumber { get; set; }
        public string Surname { get; set; }
        public string TaxNumber { get; set; }
        public string TaxOffice { get; set; }
        public string TCKN { get; set; }
        public string Tittle { get; set; }
        public int Type { get; set; }
    }
}
