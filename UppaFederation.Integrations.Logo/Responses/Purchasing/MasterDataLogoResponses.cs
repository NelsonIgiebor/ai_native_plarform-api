namespace UppaFederation.Integrations.Logo.Responses.Purchasing;

/// <summary>Supplier account (LG_xxx_CLCARD). Id is the Logo record id (LOGICALREF) within FirmNumber.</summary>
public class SupplierLogoResponse
{
    public int FirmNumber { get; set; }
    public int Id { get; set; }
    public string? Code { get; set; }
    /// <summary>Account title (DEFINITION_).</summary>
    public string? Title { get; set; }
    public string? Name { get; set; }
    public string? Surname { get; set; }
    /// <summary>Person rather than company (ISPERSCOMP = 1).</summary>
    public bool IsPerson { get; set; }
    public string? TaxNumber { get; set; }
    public string? TaxOffice { get; set; }
    public string? TaxOfficeCode { get; set; }
    /// <summary>Turkish identity number (TCKNO).</summary>
    public string? IdentityNumber { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    /// <summary>İlçe (TOWN).</summary>
    public string? District { get; set; }
    /// <summary>Semt / mahalle (DISTRICT).</summary>
    public string? Neighborhood { get; set; }
    public string? Country { get; set; }
    public string? PostalCode { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    /// <summary>Contact person (INCHARGE).</summary>
    public string? ContactPerson { get; set; }
    public string? SpecialCode { get; set; }
    public string? AuthCode { get; set; }
    /// <summary>CLCARD.CARDTYPE: 1 buyer, 2 seller, 3 buyer + seller, 4 group company.</summary>
    public int CardType { get; set; }
    public string? CardTypeName { get; set; }
    /// <summary>Account currency type as stored by Logo (CCURRENCY).</summary>
    public int CurrencyType { get; set; }
    /// <summary>Last change, Logo SQL Server clock.</summary>
    public DateTime? UpdatedAt { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Material card (LG_xxx_ITEMS).</summary>
public class MaterialLogoResponse
{
    public int FirmNumber { get; set; }
    public int Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Name2 { get; set; }
    /// <summary>ITEMS.CARDTYPE: 1 commercial goods, 10 raw material, 11 semi-finished, 12 finished, 13 consumable, …</summary>
    public int CardType { get; set; }
    public string? CardTypeName { get; set; }
    /// <summary>STGRPCODE.</summary>
    public string? GroupCode { get; set; }
    public string? SpecialCode { get; set; }
    public string? AuthCode { get; set; }
    public string? ProducerCode { get; set; }
    public string? BrandCode { get; set; }
    public string? Barcode { get; set; }
    public int UnitSetId { get; set; }
    public string? UnitSetCode { get; set; }
    public string? MainUnitCode { get; set; }
    /// <summary>VAT rate of the card (ITEMS.VAT, the purchase rate).</summary>
    public decimal VatRate { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Service card (LG_xxx_SRVCARD).</summary>
public class ServiceCardLogoResponse
{
    public int FirmNumber { get; set; }
    public int Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    /// <summary>1 purchased service (alınan hizmet), 2 sold service (verilen hizmet).</summary>
    public int CardType { get; set; }
    public string? CardTypeName { get; set; }
    public string? SpecialCode { get; set; }
    public string? AuthCode { get; set; }
    public int UnitSetId { get; set; }
    public string? UnitSetCode { get; set; }
    public string? MainUnitCode { get; set; }
    public decimal VatRate { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Unit set (LG_xxx_UNITSETF) and its units (LG_xxx_UNITSETL).</summary>
public class UnitSetLogoResponse
{
    public int FirmNumber { get; set; }
    public int Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public List<UnitLogoResponse> Units { get; set; } = new();
}

public class UnitLogoResponse
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public int LineNumber { get; set; }
    public bool IsMain { get; set; }
    /// <summary>Conversion to the main unit: 1 of this unit = ConversionFactor2 / ConversionFactor1 main units (as stored by Logo).</summary>
    public decimal ConversionFactor1 { get; set; }
    public decimal ConversionFactor2 { get; set; }
}

/// <summary>Stock of one material in one warehouse (LV_xxx_yy_GNTOTST). Warehouse -1 is Logo's total over all warehouses.</summary>
public class StockBalanceLogoResponse
{
    public int FirmNumber { get; set; }
    public int MaterialId { get; set; }
    public string? MaterialCode { get; set; }
    public string? MaterialName { get; set; }
    public string? UnitCode { get; set; }
    public int WarehouseNumber { get; set; }
    public decimal OnHand { get; set; }
    public decimal Reserved { get; set; }
    /// <summary>OnHand − Reserved.</summary>
    public decimal Available { get; set; }
}
