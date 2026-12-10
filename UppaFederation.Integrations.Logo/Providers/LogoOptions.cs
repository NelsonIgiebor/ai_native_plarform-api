namespace UppaFederation.Integrations.Logo.Providers;

/// <summary>
/// Adapter settings, section "Logo". Secrets (ApiPassword, ClientBasicAuth, DbPassword) do not belong in
/// appsettings*.json: set them as environment variables (Logo__ApiPassword, ...) or in the git-ignored
/// secrets.json next to the executable.
/// </summary>
public class LogoOptions
{
    public const string SectionName = "Logo";

    // Logo REST service
    /// <summary>Base address of the Logo REST service, e.g. http://logo-server:32001/api/v1 (no trailing "/token").</summary>
    public string ApiUrl { get; set; } = "";
    public string ApiUserName { get; set; } = "";
    public string ApiPassword { get; set; } = "";
    /// <summary>Value for the token request's "Authorization: Basic ..." header (verify against your Logo REST setup).</summary>
    public string ClientBasicAuth { get; set; } = "";
    /// <summary>Accept any TLS certificate from the Logo REST service. Only for self-signed certificates on the customer's LAN.</summary>
    public bool SkipCertificateValidation { get; set; }

    // Logo SQL Server (read-only account: db_datareader is enough)
    public string DbUrl { get; set; } = "";
    public string DbName { get; set; } = "";
    /// <summary>Empty user name means Windows integrated security.</summary>
    public string DbUserName { get; set; } = "";
    public string DbPassword { get; set; } = "";
    public bool DbEncrypt { get; set; } = true;
    /// <summary>Accept the SQL Server's certificate without validation (typical for on-premise Logo servers).</summary>
    public bool DbTrustServerCertificate { get; set; }
    public int DbCommandTimeoutSeconds { get; set; } = 60;

    /// <summary>Default firm, used when a request does not name one.</summary>
    public int FirmNumber { get; set; }
    /// <summary>Default firm's working period.</summary>
    public int PeriodNumber { get; set; }
    /// <summary>Default firm's warehouse number(s) for stock figures, e.g. "0" or "0,1,2".</summary>
    public string WareHouseNumber { get; set; } = "0";

    /// <summary>
    /// Further firms this installation serves. A request may name a firm (firmNumber) only if it is the default
    /// firm or listed here.
    /// </summary>
    public List<LogoFirmOptions> Firms { get; set; } = new();

    public LogoPurchasingOptions Purchasing { get; set; } = new();
}

public class LogoFirmOptions
{
    public int Number { get; set; }
    public int PeriodNumber { get; set; }
    /// <summary>Warehouse number(s) for stock figures; defaults to "0".</summary>
    public string? WareHouseNumber { get; set; }
}

public class LogoPurchasingOptions
{
    // Lists are null by default on purpose: the configuration binder appends to pre-filled lists, so a customer
    // setting [2] would silently get [2, 3, 2]. Read them through the methods below, which apply the defaults.

    /// <summary>CLCARD.CARDTYPE values treated as suppliers. Logo: 1 buyer, 2 seller, 3 buyer + seller, 4 group company. Default 2, 3.</summary>
    public int[]? SupplierCardTypes { get; set; }

    /// <summary>ITEMS.CARDTYPE values that are not materials (material classes), excluded from /materials. Default 20, 21 (general and table material classes).</summary>
    public int[]? ExcludedMaterialCardTypes { get; set; }

    /// <summary>INVOICE.TRCODE values returned by /purchase-invoices. Default 1 purchase, 4 received service,
    /// 6 purchase return, 12 received maturity difference, 13 received price difference, 26 producer receipt (müstahsil).
    /// 5 (received pro forma) is not an invoice and is left out.</summary>
    public int[]? InvoiceTypes { get; set; }

    /// <summary>ORFICHE.STATUS of purchase orders created through the adapter: 1 proposal (öneri),
    /// 2 not shippable (sevkedilemez), 4 shippable (sevkedilebilir).</summary>
    public int OrderStatus { get; set; } = 4;

    /// <summary>Warehouse used when neither the order nor the line names one. Null: the firm's first configured warehouse.</summary>
    public int? DefaultWarehouseNumber { get; set; }

    /// <summary>Logo REST timeout for creating a purchase order.</summary>
    public int CreateTimeoutSeconds { get; set; } = 120;

    public IReadOnlyList<int> SupplierTypes() => SupplierCardTypes is { Length: > 0 } ? SupplierCardTypes : new[] { 2, 3 };
    public IReadOnlyList<int> ExcludedMaterialTypes() => ExcludedMaterialCardTypes is { Length: > 0 } ? ExcludedMaterialCardTypes : new[] { 20, 21 };
    public IReadOnlyList<int> InvoiceTypeCodes() => InvoiceTypes is { Length: > 0 } ? InvoiceTypes : new[] { 1, 4, 6, 12, 13, 26 };
}
