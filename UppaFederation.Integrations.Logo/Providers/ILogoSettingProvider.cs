using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Token;

namespace UppaFederation.Integrations.Logo.Providers;

public interface ILogoSettingProvider
{
    /// <summary>
    /// Settings of the requested firm and period plus a Logo REST access token for that firm.
    /// Null firm or period means the configured default. Fails when the firm is not served by this adapter
    /// or the token request fails.
    /// </summary>
    Task<BaseLogoResponse<GetTokenLogoResponse>> GetLogoSettingAsync(int? firmNumber = null, int? periodNumber = null);

    /// <summary>
    /// Settings of the requested firm and period without a token (no network call). For SQL reads, so that
    /// reading keeps working when the Logo REST service is down.
    /// </summary>
    BaseLogoResponse<GetTokenLogoResponse> GetDbSetting(int? firmNumber = null, int? periodNumber = null);

    /// <summary>Firms this adapter serves: the default firm first.</summary>
    IReadOnlyList<GetTokenLogoResponse> GetFirms();

    /// <summary>Accept any TLS certificate from the Logo REST service (Logo:SkipCertificateValidation).</summary>
    bool SkipCertificateValidation { get; }
}
