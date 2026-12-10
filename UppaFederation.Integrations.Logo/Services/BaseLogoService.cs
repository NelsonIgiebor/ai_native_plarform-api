using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Base;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Token;
using RestSharp;

namespace UppaFederation.Integrations.Logo.Services;

public class BaseLogoService
{
    protected readonly ILogoSettingProvider logoSettingProvider;
    public BaseLogoService(ILogoSettingProvider logoSettingProvider)
    {
        this.logoSettingProvider = logoSettingProvider;
    }

    /// <summary>Settings of the default firm and a Logo REST token (for REST calls).</summary>
    public async Task<BaseLogoResponse<GetTokenLogoResponse>> GetLogoSettingAsync()
    {
        return await logoSettingProvider.GetLogoSettingAsync();
    }

    /// <summary>Settings of the requested firm/period and a Logo REST token for that firm (for REST calls).</summary>
    public Task<BaseLogoResponse<GetTokenLogoResponse>> GetLogoSettingAsync(int? firmNumber, int? periodNumber) =>
        logoSettingProvider.GetLogoSettingAsync(firmNumber, periodNumber);

    /// <summary>Settings of the firm/period named in the request, without a token (for SQL reads).</summary>
    protected BaseLogoResponse<GetTokenLogoResponse> GetDbSetting(BaseLogoRequest? request) =>
        logoSettingProvider.GetDbSetting(request?.FirmNumber, request?.PeriodNumber);

    protected RestClient CreateRestClient(string baseUrl, TimeSpan? timeout = null)
    {
        var options = new RestClientOptions(baseUrl);
        if (logoSettingProvider.SkipCertificateValidation)
        {
            options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }
        if (timeout.HasValue)
        {
            options.Timeout = timeout.Value;
        }
        return new RestClient(options);
    }
    public long PackTime()
    {
        var dateTime = DateTime.Now;
        return dateTime.Hour * 65536 * 256 + dateTime.Minute * 65536 + dateTime.Second * 256;
    }
    public long PackDate(DateTime? date)
    {
        date = date.HasValue ? date : DateTime.Now;
        var a = Convert.ToUInt32(date.Value.Year) * Convert.ToUInt32(65536);
        var b = date.Value.Month * 256;
        var c = date.Value.Day;
        return a + b + c;
    }
}
