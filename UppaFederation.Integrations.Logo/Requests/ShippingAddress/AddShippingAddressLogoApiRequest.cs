using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace UppaFederation.Integrations.Logo.Requests.ShippingAddress
{
    public class AddShippingAddressLogoApiRequest
    {
        public AddShippingAddressLogoApiRequest()
        {
            ARP_CODE = "";
            CODE = "";
            DESCRIPTION = "";
            AUXIL_CODE = "";
            AUTH_CODE = "";
            ADDRESS1 = "";
            ADDRESS2 = "";
            TOWN_CODE = "";
            TOWN = "";
            CITY_CODE = "";
            CITY = "";
            COUNTRY_CODE = "TR";
            COUNTRY = "TÜRKİYE";
            POSTAL_CODE = "";
            TELEPHONE1 = "";
            TELEPHONE2 = "";
            FAX = "";
            TAX_NR = "";
            TAX_OFFICE = "";
            TRADING_GRP = "";
            VAT_NR = "";
            INCHANGE = "";
            LONGITUDE = "";
            LATITUDE = "";
            CITY_ID = "";
            TOWN_ID = "";
            EMAIL_ADDR = "";
        }
        public string ARP_CODE { get; set; }
        public string CODE { get; set; }
        public string DESCRIPTION { get; set; }
        public string AUXIL_CODE { get; set; }
        public string AUTH_CODE { get; set; }
        public string ADDRESS1 { get; set; }
        public string ADDRESS2 { get; set; }
        public string TOWN_CODE { get; set; }
        public string TOWN { get; set; }
        public string DISTRICT { get; set; }
        public string CITY_CODE { get; set; }
        public string CITY { get; set; }
        public string COUNTRY_CODE { get; set; }
        public string COUNTRY { get; set; }
        public string POSTAL_CODE { get; set; }
        public string TELEPHONE1 { get; set; }
        public string TELEPHONE2 { get; set; }
        public string FAX { get; set; }
        public string TAX_NR { get; set; }
        public string TAX_OFFICE { get; set; }
        public string TRADING_GRP { get; set; }
        public string VAT_NR { get; set; }
        public string INCHANGE { get; set; }
        public string LONGITUDE { get; set; }
        public string LATITUDE { get; set; }
        public string CITY_ID { get; set; }
        public string TOWN_ID { get; set; }
        public string EMAIL_ADDR { get; set; }
        public string TCKNO { get; set; }
    }
}
