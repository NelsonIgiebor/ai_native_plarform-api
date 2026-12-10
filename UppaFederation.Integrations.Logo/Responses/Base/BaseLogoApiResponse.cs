
namespace UppaFederation.Integrations.Logo.Responses.Base;

public class BaseLogoApiResponse
{
    public string Message { get; set; }
    public Errors ModelState { get; set; }
    public string Error
    {
        get
        {
            return ModelState != null &&
                ModelState.ValError0 != null &&
                ModelState.ValError0.Any() &&
                ModelState.ValError0[0] != null ? ModelState.ValError0[0] : null;

        }
    }
}
public class Errors
{
    public string[] ValError0 { get; set; }

}
