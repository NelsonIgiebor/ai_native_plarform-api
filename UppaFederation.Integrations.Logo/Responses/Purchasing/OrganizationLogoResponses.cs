namespace UppaFederation.Integrations.Logo.Responses.Purchasing;

/// <summary>A Logo firm served by this adapter (L_CAPIFIRM) with its periods, divisions and departments.</summary>
public class CompanyLogoResponse
{
    public int FirmNumber { get; set; }
    public string? Name { get; set; }
    public string? Title { get; set; }
    public string? TaxNumber { get; set; }
    public string? TaxOffice { get; set; }
    /// <summary>The adapter's default firm (used when a request names none).</summary>
    public bool IsDefault { get; set; }
    /// <summary>Period the adapter reads by default for this firm.</summary>
    public int ConfiguredPeriodNumber { get; set; }
    /// <summary>Warehouses the adapter uses for stock figures of this firm.</summary>
    public List<int> StockWarehouseNumbers { get; set; } = new();
    public List<PeriodLogoResponse> Periods { get; set; } = new();
    public List<DivisionLogoResponse> Divisions { get; set; } = new();
    public List<DepartmentLogoResponse> Departments { get; set; } = new();
}

public class PeriodLogoResponse
{
    public int Number { get; set; }
    public DateTime? BeginDate { get; set; }
    public DateTime? EndDate { get; set; }
}

/// <summary>Division (işyeri), L_CAPIDIV.</summary>
public class DivisionLogoResponse
{
    public int Number { get; set; }
    public string? Name { get; set; }
}

/// <summary>Department (bölüm), L_CAPIDEPT.</summary>
public class DepartmentLogoResponse
{
    public int Number { get; set; }
    public string? Name { get; set; }
}

/// <summary>Warehouse (ambar), L_CAPIWHOUSE.</summary>
public class WarehouseLogoResponse
{
    public int FirmNumber { get; set; }
    public int Number { get; set; }
    public string? Name { get; set; }
    public int DivisionNumber { get; set; }
    public int FactoryNumber { get; set; }
    public int CostGroup { get; set; }
}

/// <summary>GET /api/info: what this adapter is and which firms it serves. Lets Uppa pin the contract version.</summary>
public class AdapterInfoLogoResponse
{
    public string Name { get; set; } = "";
    /// <summary>Version of the HTTP contract (routes, fields, envelope). Raised on every change callers can see.</summary>
    public string ContractVersion { get; set; } = "";
    public string? AssemblyVersion { get; set; }
    public int DefaultFirmNumber { get; set; }
    public List<int> FirmNumbers { get; set; } = new();
}
