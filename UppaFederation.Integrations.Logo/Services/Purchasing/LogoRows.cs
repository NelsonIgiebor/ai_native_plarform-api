namespace UppaFederation.Integrations.Logo.Services.Purchasing;

// Raw rows read with Dapper. Queries select "X.*" for Logo tables, so a column that a Logo version does not
// have simply stays empty instead of failing the query; only columns used in WHERE/ORDER BY/JOIN must exist.
// Property names are Logo column names (or the alias given in the query).

public sealed class CapiFirmRow
{
    public int NR { get; set; }
    public string? NAME { get; set; }
    public string? TITLE { get; set; }
    public string? TAXNR { get; set; }
    public string? TAXOFF { get; set; }
}

public sealed class CapiPeriodRow
{
    public int FIRMNR { get; set; }
    public int NR { get; set; }
    public DateTime? BEGDATE { get; set; }
    public DateTime? ENDDATE { get; set; }
}

public sealed class CapiNamedRow
{
    public int FIRMNR { get; set; }
    public int NR { get; set; }
    public string? NAME { get; set; }
}

public sealed class CapiWarehouseRow
{
    public int FIRMNR { get; set; }
    public int NR { get; set; }
    public string? NAME { get; set; }
    public int DIVISNR { get; set; }
    public int FACTNR { get; set; }
    public int COSTGRP { get; set; }
}

public sealed class UnitSetRow
{
    public int LOGICALREF { get; set; }
    public string? CODE { get; set; }
    public string? NAME { get; set; }
}

public sealed class UnitLineRow
{
    public int LOGICALREF { get; set; }
    public int UNITSETREF { get; set; }
    public string? CODE { get; set; }
    public string? NAME { get; set; }
    public int LINENR { get; set; }
    public int MAINUNIT { get; set; }
    public decimal CONVFACT1 { get; set; }
    public decimal CONVFACT2 { get; set; }
}

public sealed class ItemUnitRow
{
    public int ITEMREF { get; set; }
    public int UNITLINEREF { get; set; }
    public decimal CONVFACT1 { get; set; }
    public decimal CONVFACT2 { get; set; }
}

public sealed class AccountRow
{
    public int LOGICALREF { get; set; }
    public string? CODE { get; set; }
    public string? DEFINITION_ { get; set; }
    public string? NAME { get; set; }
    public string? SURNAME { get; set; }
    public int ISPERSCOMP { get; set; }
    public string? TAXNR { get; set; }
    public string? TAXOFFICE { get; set; }
    public string? TAXOFFCODE { get; set; }
    public string? TCKNO { get; set; }
    public string? ADDR1 { get; set; }
    public string? ADDR2 { get; set; }
    public string? CITY { get; set; }
    public string? TOWN { get; set; }
    public string? DISTRICT { get; set; }
    public string? COUNTRY { get; set; }
    public string? POSTCODE { get; set; }
    public string? TELCODES1 { get; set; }
    public string? TELNRS1 { get; set; }
    public string? EMAILADDR { get; set; }
    public string? INCHARGE { get; set; }
    public string? SPECODE { get; set; }
    public string? CYPHCODE { get; set; }
    public int CARDTYPE { get; set; }
    public int CCURRENCY { get; set; }
    public int ACTIVE { get; set; }
    public DateTime? ChangedAt { get; set; }
}

public sealed class ItemRow
{
    public int LOGICALREF { get; set; }
    public string? CODE { get; set; }
    public string? NAME { get; set; }
    public string? NAME2 { get; set; }
    public int CARDTYPE { get; set; }
    public string? STGRPCODE { get; set; }
    public string? SPECODE { get; set; }
    public string? CYPHCODE { get; set; }
    public string? PRODUCERCODE { get; set; }
    public int UNITSETREF { get; set; }
    public decimal VAT { get; set; }
    public int ACTIVE { get; set; }
    public DateTime? ChangedAt { get; set; }
    public string? UnitSetCode { get; set; }
    public string? MainUnitCode { get; set; }
    public string? BrandCode { get; set; }
    public string? Barcode { get; set; }
}

public sealed class ServiceCardRow
{
    public int LOGICALREF { get; set; }
    public string? CODE { get; set; }
    public string? DEFINITION_ { get; set; }
    public int CARDTYPE { get; set; }
    public string? SPECODE { get; set; }
    public string? CYPHCODE { get; set; }
    public int UNITSETREF { get; set; }
    public decimal VAT { get; set; }
    public int ACTIVE { get; set; }
    public DateTime? ChangedAt { get; set; }
    public string? UnitSetCode { get; set; }
    public string? MainUnitCode { get; set; }
}

public sealed class StockRow
{
    public int MaterialId { get; set; }
    public string? MaterialCode { get; set; }
    public string? MaterialName { get; set; }
    public string? UnitCode { get; set; }
    public int WarehouseNumber { get; set; }
    public decimal OnHand { get; set; }
    public decimal Reserved { get; set; }
}

/// <summary>Order or invoice header (ORFICHE / INVOICE share these columns).</summary>
public sealed class DocumentHeaderRow
{
    public int LOGICALREF { get; set; }
    public int TRCODE { get; set; }
    public string? FICHENO { get; set; }
    public DateTime? DATE_ { get; set; }
    public long TIME_ { get; set; }
    public string? DOCODE { get; set; }
    public string? DOCTRACKINGNR { get; set; }
    public string? SPECODE { get; set; }
    public string? CYPHCODE { get; set; }
    public int CLIENTREF { get; set; }
    public int SOURCEINDEX { get; set; }
    public int BRANCH { get; set; }
    public int DEPARTMENT { get; set; }
    public int STATUS { get; set; }
    public int CANCELLED { get; set; }
    public decimal GROSSTOTAL { get; set; }
    public decimal TOTALDISCOUNTS { get; set; }
    public decimal TOTALVAT { get; set; }
    public decimal NETTOTAL { get; set; }
    public int TRCURR { get; set; }
    public decimal TRRATE { get; set; }
    public string? GENEXP1 { get; set; }
    public string? GENEXP2 { get; set; }
    public string? GENEXP3 { get; set; }
    public string? GENEXP4 { get; set; }
    public string? SupplierCode { get; set; }
    public string? SupplierTitle { get; set; }
    public string? PaymentPlanCode { get; set; }
    public DateTime? ChangedAt { get; set; }
    public int OpenLineCount { get; set; }
}

/// <summary>Order line (ORFLINE) or invoice line (STLINE).</summary>
public sealed class DocumentLineRow
{
    public int LOGICALREF { get; set; }
    public int ORDFICHEREF { get; set; }
    public int ORDTRANSREF { get; set; }
    public int INVOICEREF { get; set; }
    public int STFICHEREF { get; set; }
    public int STOCKREF { get; set; }
    public int LINETYPE { get; set; }
    public int LINENO_ { get; set; }
    public decimal AMOUNT { get; set; }
    public decimal SHIPPEDAMOUNT { get; set; }
    public decimal PRICE { get; set; }
    public decimal TOTAL { get; set; }
    public decimal DISCPER { get; set; }
    public decimal VAT { get; set; }
    public decimal VATAMNT { get; set; }
    public decimal VATMATRAH { get; set; }
    public decimal LINENET { get; set; }
    public int SOURCEINDEX { get; set; }
    public int CLOSED { get; set; }
    public DateTime? DUEDATE { get; set; }
    public string? LINEEXP { get; set; }
    public string? ItemCode { get; set; }
    public string? ItemName { get; set; }
    public string? UnitCode { get; set; }
    public string? OrderNumber { get; set; }
}

public sealed class InvoiceOrderLinkRow
{
    public int INVOICEREF { get; set; }
    public int ORDFICHEREF { get; set; }
}
