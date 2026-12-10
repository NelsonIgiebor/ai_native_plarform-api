namespace UppaFederation.Integrations.Logo.Responses.Purchasing;

/// <summary>Purchase order (LG_xxx_yy_ORFICHE, TRCODE = 1). Id is the Logo record id within FirmNumber and PeriodNumber.</summary>
public class PurchaseOrderLogoResponse
{
    public int FirmNumber { get; set; }
    public int PeriodNumber { get; set; }
    public int Id { get; set; }
    /// <summary>Order number (FICHENO).</summary>
    public string? Number { get; set; }
    public DateTime? Date { get; set; }
    /// <summary>Document number (DOCODE).</summary>
    public string? DocumentNumber { get; set; }
    /// <summary>DOCTRACKINGNR: the platform reference for orders created through the adapter.</summary>
    public string? PlatformReference { get; set; }
    public string? SpecialCode { get; set; }
    public string? AuthCode { get; set; }
    public int SupplierId { get; set; }
    public string? SupplierCode { get; set; }
    public string? SupplierTitle { get; set; }
    public int WarehouseNumber { get; set; }
    public int DivisionNumber { get; set; }
    public int DepartmentNumber { get; set; }
    /// <summary>1 proposal, 2 not shippable, 4 shippable.</summary>
    public int Status { get; set; }
    public string? StatusName { get; set; }
    public bool IsCancelled { get; set; }
    public string? PaymentPlanCode { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal VatTotal { get; set; }
    public decimal NetTotal { get; set; }
    /// <summary>Transaction currency as stored by Logo (TRCURR; 0 is local currency).</summary>
    public int CurrencyType { get; set; }
    public decimal ExchangeRate { get; set; }
    public string? Note { get; set; }
    /// <summary>Material and service lines still to be received.</summary>
    public int OpenLineCount { get; set; }
    /// <summary>No open lines and not cancelled.</summary>
    public bool IsCompleted { get; set; }
    /// <summary>Last change of the order header, Logo SQL Server clock. Receipts against the order do not change it.</summary>
    public DateTime? UpdatedAt { get; set; }
    /// <summary>Only on POST: true when an order with the same platform reference already existed and nothing was created.</summary>
    public bool AlreadyExisted { get; set; }
    /// <summary>Filled when lines were requested (always for a single order).</summary>
    public List<PurchaseOrderLineLogoResponse>? Lines { get; set; }
}

public class PurchaseOrderLineLogoResponse
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int LineNumber { get; set; }
    /// <summary>0 material, 1 promotion, 2 discount, 3 expense, 4 service.</summary>
    public int LineType { get; set; }
    public string? LineTypeName { get; set; }
    /// <summary>Material (ITEMS) or service (SRVCARD) id, depending on LineType.</summary>
    public int ItemId { get; set; }
    public string? ItemCode { get; set; }
    public string? ItemName { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    /// <summary>Quantity − ReceivedQuantity, 0 for closed lines.</summary>
    public decimal RemainingQuantity { get; set; }
    public string? UnitCode { get; set; }
    public decimal Price { get; set; }
    public decimal Total { get; set; }
    public decimal DiscountRate { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal VatBase { get; set; }
    public decimal NetTotal { get; set; }
    public int WarehouseNumber { get; set; }
    /// <summary>Expected delivery date (DUEDATE).</summary>
    public DateTime? DueDate { get; set; }
    public bool IsClosed { get; set; }
    public string? Note { get; set; }
}

/// <summary>Purchase-side invoice (LG_xxx_yy_INVOICE).</summary>
public class PurchaseInvoiceLogoResponse
{
    public int FirmNumber { get; set; }
    public int PeriodNumber { get; set; }
    public int Id { get; set; }
    /// <summary>INVOICE.TRCODE, e.g. 1 purchase, 4 received service, 6 purchase return.</summary>
    public int Type { get; set; }
    public string? TypeName { get; set; }
    public bool IsReturn { get; set; }
    public string? Number { get; set; }
    public DateTime? Date { get; set; }
    /// <summary>Document number (DOCODE), usually the supplier's invoice number.</summary>
    public string? DocumentNumber { get; set; }
    public string? SpecialCode { get; set; }
    public string? AuthCode { get; set; }
    public int SupplierId { get; set; }
    public string? SupplierCode { get; set; }
    public string? SupplierTitle { get; set; }
    public int WarehouseNumber { get; set; }
    public int DivisionNumber { get; set; }
    public int DepartmentNumber { get; set; }
    public bool IsCancelled { get; set; }
    public decimal GrossTotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal VatTotal { get; set; }
    public decimal NetTotal { get; set; }
    public int CurrencyType { get; set; }
    public decimal ExchangeRate { get; set; }
    public string? Note { get; set; }
    /// <summary>Purchase orders (Logo ids) referred to by the invoice lines.</summary>
    public List<int> OrderIds { get; set; } = new();
    public DateTime? UpdatedAt { get; set; }
    public List<PurchaseInvoiceLineLogoResponse>? Lines { get; set; }
}

public class PurchaseInvoiceLineLogoResponse
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public int LineType { get; set; }
    public string? LineTypeName { get; set; }
    public int ItemId { get; set; }
    public string? ItemCode { get; set; }
    public string? ItemName { get; set; }
    public decimal Quantity { get; set; }
    public string? UnitCode { get; set; }
    public decimal Price { get; set; }
    public decimal Total { get; set; }
    public decimal DiscountRate { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal VatBase { get; set; }
    public decimal NetTotal { get; set; }
    public int WarehouseNumber { get; set; }
    /// <summary>Purchase order and order line the invoice line comes from (0 when none).</summary>
    public int OrderId { get; set; }
    public int OrderLineId { get; set; }
    public string? OrderNumber { get; set; }
    /// <summary>Goods receipt (irsaliye, STFICHE) the line comes from (0 when none).</summary>
    public int ReceiptId { get; set; }
    public string? Note { get; set; }
}
