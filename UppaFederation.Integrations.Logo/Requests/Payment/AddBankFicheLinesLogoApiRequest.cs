using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace UppaFederation.Integrations.Logo.Requests.Payment
{
    public class AddBankFicheLinesLogoApiRequest
    {
        public List<AddBankFicheLineLogoApiRequest> items { get; set; }
    }
}
