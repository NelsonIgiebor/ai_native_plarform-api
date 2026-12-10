
namespace UppaFederation.Integrations.Logo.Responses.Token;

/// <summary>
/// Logo REST token fields plus the resolved settings of one firm and period. Built fresh for every call by
/// ILogoSettingProvider, so services may read it without locking.
/// </summary>
public class GetTokenLogoResponse
{
    public string access_token { get; set; }
    public string token_type { get; set; }
    public int expires_in { get; set; }
    public string refresh_token { get; set; }
    public string asclient_id { get; set; }
    public string userName { get; set; }
    public string firmNo { get; set; }
    public string sessionId { get; set; }
    public string dbName { get; set; }
    public string logoDB { get; set; }
    public string isLoginEx { get; set; }
    public string isLogoPlugin { get; set; }
    public string idmToken { get; set; }
    public string issued { get; set; }
    public string expires { get; set; }
    public DateTime ExpiresDate { get; set; }
    public string ApiPassword { get; set; }

    public string ApiUrl { get; set; }

    public string ApiUserName { get; set; }

    public string DbName { get; set; }

    public string DbPassword { get; set; }

    public string DbUrl { get; set; }

    public string DbUserName { get; set; }

    public int FirmNumber { get; set; }

    public long Id { get; set; }

    public int PeriodNumber { get; set; }
    /// <summary>Warehouse number(s) for stock figures, validated as a comma-separated list of integers.</summary>
    public string WareHouseNumber { get; set; }
    /// <summary>True when the firm is the adapter's default firm (Logo:FirmNumber).</summary>
    public bool IsDefaultFirm { get; set; }
    public int CommandTimeoutSeconds { get; set; } = 60;
    public string StrFirmNr { get { return FirmNumber.ToString().PadLeft(3, '0'); } }
    public string StrPeriodNr { get { return PeriodNumber.ToString().PadLeft(2, '0'); } }
    /// <summary>Built by the provider with SqlConnectionStringBuilder (encryption and authentication from Logo options).</summary>
    public string ConnectionString { get; set; }

    /// <summary>Warehouse numbers of WareHouseNumber as integers.</summary>
    public IReadOnlyList<int> WarehouseNumbers =>
        (WareHouseNumber ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(int.Parse)
            .ToList();

    public GetTokenLogoResponse Clone() => (GetTokenLogoResponse)MemberwiseClone();
}
