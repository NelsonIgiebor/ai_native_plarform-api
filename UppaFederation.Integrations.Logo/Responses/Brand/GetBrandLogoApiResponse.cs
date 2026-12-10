using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Responses.Brand
{
    public class GetBrandLogoApiResponse
    {
        public int LOGICALREF { get; set; }
        public string CODE { get; set; }
        public string DESCR { get; set; }
        public string SPECODE { get; set; }
        public string CYPHCODE { get; set; }
        public int CAPIBLOCK_CREATEDBY { get; set; }
        public DateTime CAPIBLOCK_CREADEDDATE { get; set; }
        public int CAPIBLOCK_CREATEDHOUR { get; set; }
        public int CAPIBLOCK_CREATEDMIN { get; set; }
        public int CAPIBLOCK_CREATEDSEC { get; set; }
        public int CAPIBLOCK_MODIFIEDBY { get; set; }
        public DateTime CAPIBLOCK_MODIFIEDDATE { get; set; }
        public int CAPIBLOCK_MODIFIEDHOUR { get; set; }
        public int CAPIBLOCK_MODIFIEDMIN { get; set; }
        public int CAPIBLOCK_MODIFIEDSEC { get; set; }
        public int SITEID { get; set; }
        public int RECSTATUS { get; set; }
        public int ORGLOGICREF { get; set; }
        public DateTime? ChangedAt { get; set; }
    }
}
