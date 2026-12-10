using UppaFederation.Integrations.Logo.Requests.Base;

namespace UppaFederation.Integrations.Logo.Requests.Purchasing;

/// <summary>GET /api/units — unit sets (LG_xxx_UNITSETF) with their units (LG_xxx_UNITSETL).</summary>
public class GetUnitSetLogoRequest : BaseLogoRequest
{
    public string? Code { get; set; }
    public string? Name { get; set; }
}

/// <summary>GET /api/suppliers — accounts (LG_xxx_CLCARD) whose card type is a supplier type (Logo:Purchasing:SupplierCardTypes).</summary>
public class GetSupplierLogoRequest : BaseLogoRequest
{
    public string? Code { get; set; }
    /// <summary>Contains, on the account title (DEFINITION_).</summary>
    public string? Title { get; set; }
    /// <summary>Exact match on tax number or Turkish identity number.</summary>
    public string? TaxNumber { get; set; }
}

/// <summary>GET /api/materials — material cards (LG_xxx_ITEMS) without material classes.</summary>
public class GetMaterialLogoRequest : BaseLogoRequest
{
    public string? Code { get; set; }
    public string? Name { get; set; }
    /// <summary>Exact match on STGRPCODE.</summary>
    public string? GroupCode { get; set; }
    /// <summary>ITEMS.CARDTYPE, e.g. 1 commercial goods, 10 raw material.</summary>
    public int? CardType { get; set; }
}

/// <summary>GET /api/services — service cards (LG_xxx_SRVCARD).</summary>
public class GetServiceCardLogoRequest : BaseLogoRequest
{
    public string? Code { get; set; }
    public string? Name { get; set; }
    /// <summary>1 purchased service (alınan hizmet), 2 sold service (verilen hizmet). Empty: both.</summary>
    public int? CardType { get; set; }
}

/// <summary>GET /api/stock-balances — on-hand and reserved quantities per material and warehouse (LV_xxx_yy_GNTOTST).</summary>
public class GetStockBalanceLogoRequest : BaseLogoRequest
{
    public int? MaterialId { get; set; }
    /// <summary>Exact material code.</summary>
    public string? MaterialCode { get; set; }
    /// <summary>One warehouse. -1 returns Logo's all-warehouse totals. Empty: every warehouse, without totals.</summary>
    public int? WarehouseNumber { get; set; }
    /// <summary>Also return rows where on-hand and reserved are both zero.</summary>
    public bool IncludeZero { get; set; }
}

/// <summary>GET /api/purchase-orders — purchase orders (LG_xxx_yy_ORFICHE, TRCODE = 1).</summary>
public class GetPurchaseOrderLogoRequest : BaseLogoRequest
{
    /// <summary>Contains, on the order number (FICHENO).</summary>
    public string? Number { get; set; }
    /// <summary>Exact match on the platform reference written to DOCTRACKINGNR when the order was created through the adapter.</summary>
    public string? PlatformReference { get; set; }
    /// <summary>Exact match on the document number (DOCODE).</summary>
    public string? DocumentNumber { get; set; }
    public string? SupplierCode { get; set; }
    public int? SupplierId { get; set; }
    /// <summary>1 proposal, 2 not shippable, 4 shippable.</summary>
    public int? Status { get; set; }
    public DateTime? DateFrom { get; set; }
    /// <summary>Inclusive.</summary>
    public DateTime? DateTo { get; set; }
    /// <summary>Only orders with at least one material or service line still to be received.</summary>
    public bool OpenOnly { get; set; }
    public bool IncludeCancelled { get; set; }
    public bool IncludeLines { get; set; }
}

/// <summary>GET /api/purchase-invoices — purchase-side invoices (LG_xxx_yy_INVOICE, TRCODE in Logo:Purchasing:InvoiceTypes).</summary>
public class GetPurchaseInvoiceLogoRequest : BaseLogoRequest
{
    /// <summary>Contains, on the invoice number (FICHENO).</summary>
    public string? Number { get; set; }
    /// <summary>Exact match on the document number (DOCODE), usually the supplier's invoice number.</summary>
    public string? DocumentNumber { get; set; }
    public string? SupplierCode { get; set; }
    public int? SupplierId { get; set; }
    /// <summary>INVOICE.TRCODE, e.g. 1 purchase invoice, 4 received service invoice.</summary>
    public int? Type { get; set; }
    public DateTime? DateFrom { get; set; }
    /// <summary>Inclusive.</summary>
    public DateTime? DateTo { get; set; }
    /// <summary>Only invoices with a line that refers to this purchase order (Logo id).</summary>
    public int? OrderId { get; set; }
    public bool IncludeCancelled { get; set; }
    public bool IncludeLines { get; set; }
}

/// <summary>POST /api/purchase-orders.</summary>
public class AddPurchaseOrderLogoRequest
{
    /// <summary>Logo firm. Empty: the adapter's default firm. The order is created in the firm's configured period.</summary>
    public int? FirmNumber { get; set; }
    /// <summary>
    /// Required. The platform's reference of this order (e.g. its order number). Written to DOCTRACKINGNR (Doküman İzleme No).
    /// A second request with the same reference returns the existing Logo order instead of creating another one.
    /// </summary>
    public string? PlatformReference { get; set; }
    /// <summary>Required. Supplier account code (CLCARD.CODE).</summary>
    public string? SupplierCode { get; set; }
    /// <summary>Order date. Empty: now.</summary>
    public DateTime? Date { get; set; }
    /// <summary>Order number (FICHENO). Empty: Logo numbers the order.</summary>
    public string? Number { get; set; }
    /// <summary>Document number (DOCODE).</summary>
    public string? DocumentNumber { get; set; }
    /// <summary>Warehouse for lines that do not name one. Empty: Logo:Purchasing:DefaultWarehouseNumber or the firm's first configured warehouse.</summary>
    public int? WarehouseNumber { get; set; }
    /// <summary>Division (işyeri) number. Empty: 0.</summary>
    public int? DivisionNumber { get; set; }
    /// <summary>Department (bölüm) number. Empty: 0.</summary>
    public int? DepartmentNumber { get; set; }
    /// <summary>Payment plan code (PAYPLANS.CODE).</summary>
    public string? PaymentPlanCode { get; set; }
    /// <summary>Special code (SPECODE).</summary>
    public string? SpecialCode { get; set; }
    /// <summary>Authorization code (CYPHCODE).</summary>
    public string? AuthCode { get; set; }
    /// <summary>Up to 200 characters, stored in four 50-character note fields.</summary>
    public string? Note { get; set; }
    /// <summary>1 proposal, 2 not shippable, 4 shippable. Empty: Logo:Purchasing:OrderStatus.</summary>
    public int? Status { get; set; }
    public List<AddPurchaseOrderLineLogoRequest> Lines { get; set; } = new();
}

public class AddPurchaseOrderLineLogoRequest
{
    /// <summary>0 material (ITEMS), 4 service (SRVCARD).</summary>
    public int Type { get; set; }
    /// <summary>Required. Material or service code.</summary>
    public string? Code { get; set; }
    /// <summary>Required, greater than zero, in UnitCode.</summary>
    public decimal Quantity { get; set; }
    /// <summary>Unit code of the card's unit set. Empty: the main unit.</summary>
    public string? UnitCode { get; set; }
    /// <summary>Net unit price in local currency, excluding VAT. Discounts are not sent separately: send the discounted price.</summary>
    public decimal Price { get; set; }
    /// <summary>VAT rate. Empty: the card's VAT rate.</summary>
    public decimal? VatRate { get; set; }
    /// <summary>Expected delivery date (ORFLINE.DUEDATE).</summary>
    public DateTime? DueDate { get; set; }
    public int? WarehouseNumber { get; set; }
    /// <summary>Line description, up to 250 characters.</summary>
    public string? Note { get; set; }
}
