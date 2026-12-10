using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace UppaFederation.Integrations.Logo.Requests.Customer
{
    public class AddCustomerLogoApiRequest
    {
        public AddCustomerLogoApiRequest()
        {
            this.RECORD_STATUS = 0;
            this.ACCOUNT_TYPE = 0;
            this.CODE = "";
            this.TITLE = "";
            this.ADDRESS1 = "";
            this.CITY = "";
            this.COUNTRY = "TÜRKİYE";
            this.COUNTRY_CODE = "TR";
            this.TCKNO = "";
            this.E_MAIL = "";
            this.TAX_ID = "";
            this.TAX_OFFICE = "";
            this.TOWN = "";
            this.DISTRICT = "";
            this.NAME = "";
            this.SURNAME = "";
            this.PERSCOMPANY = 0;
        }
        public int DATA_REFERENCE { get; set; }
        public int RECORD_STATUS { get; set; }
        public int ACCOUNT_TYPE { get; set; }
        public string CODE { get; set; }
        public string TITLE { get; set; }
        public string ADDRESS1 { get; set; }
        public string CITY { get; set; }
        public string COUNTRY { get; set; }
        public string COUNTRY_CODE { get; set; }
        public string TCKNO { get; set; }
        public string E_MAIL { get; set; }
        public string TAX_ID { get; set; }
        public string TAX_OFFICE { get; set; }
        public string TOWN { get; set; }
        public string DISTRICT { get; set; }
        public string NAME { get; set; }
        public string SURNAME { get; set; }
        public int PERSCOMPANY { get; set; }
        public int TYPE { get; set; }
        public string AUTH_CODE { get; set; }
        public string AUXIL_CODE { get; set; }
        public string TELEPHONE1_CODE { get; set; }
        public string TELEPHONE1 { get; set; }
        public string TELEPHONE2_CODE { get; set; }
        public string TELEPHONE2 { get; set; }
        public string POSTAL_CODE { get; set; }
        public int PURCHBRWS { get; set; }
        public int SALESBRWS { get; set; }
        public int IMPBRWS { get; set; }
        public int EXPBRWS { get; set; }
        public int FINBRWS { get; set; }
        public int PROFILE_ID { get; set; }
        public int PROFILEID_DESP { get; set; }
        public int CREATE_WH_FICHE { get; set; }
    }
}
