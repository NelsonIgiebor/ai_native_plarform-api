namespace UppaFederation.Integrations.Logo.Requests.Base;

public class BaseLogoRequest
{
    public int Skip { get; set; }
    public int Take { get; set; }
    /// <summary>Only records created or changed at/after this time (Logo SQL Server clock). Use the previous response's ServerTime.</summary>
    public DateTime? ModifiedSince { get; set; }
    /// <summary>Also return passive (ACTIVE = 1) records, flagged with IsActive = false. Needed for incremental sync.</summary>
    public bool IncludeInactive { get; set; }
    /// <summary>Logo firm to read. Empty: the adapter's default firm. Must be one of the firms the adapter serves.</summary>
    public int? FirmNumber { get; set; }
    /// <summary>Logo period to read (period tables such as orders and invoices). Empty: the firm's configured period.</summary>
    public int? PeriodNumber { get; set; }
}
