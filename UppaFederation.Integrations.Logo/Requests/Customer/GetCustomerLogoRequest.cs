using UppaFederation.Integrations.Logo.Requests.Base; 

namespace UppaFederation.Integrations.Logo.Requests.Customer;

public class GetCustomerLogoRequest : BaseLogoRequest
{
    public long Id { get; set; }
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
}
