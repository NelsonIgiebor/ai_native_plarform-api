namespace UppaFederation.Integrations.Logo.Services;

/// <summary>
/// Labels for Logo code values, so callers do not need to know Logo's numbering. The raw value is always
/// returned next to the label; mappings to canonical values belong in Uppa, not here.
/// </summary>
public static class LogoCodes
{
    /// <summary>ORFICHE.TRCODE of a purchase order (2 is a sales order).</summary>
    public const int PurchaseOrderTrCode = 1;

    /// <summary>Order and invoice line types (ORFLINE.LINETYPE, STLINE.LINETYPE).</summary>
    public const int LineTypeMaterial = 0;
    public const int LineTypePromotion = 1;
    public const int LineTypeDiscount = 2;
    public const int LineTypeExpense = 3;
    public const int LineTypeService = 4;

    public static string LineTypeName(int lineType) => lineType switch
    {
        0 => "Malzeme",
        1 => "Promosyon",
        2 => "İndirim",
        3 => "Masraf",
        4 => "Hizmet",
        5 => "Depozito",
        6 => "Karma Koli",
        _ => "Diğer"
    };

    /// <summary>Line types whose STOCKREF points to LG_xxx_ITEMS.</summary>
    public static readonly int[] ItemLineTypes = { 0, 1, 5, 6 };

    /// <summary>ORFICHE.STATUS.</summary>
    public static string OrderStatusName(int status) => status switch
    {
        1 => "Öneri",
        2 => "Sevkedilemez",
        4 => "Sevkedilebilir",
        _ => "Diğer"
    };

    public static readonly int[] OrderStatuses = { 1, 2, 4 };

    /// <summary>INVOICE.TRCODE.</summary>
    public static string InvoiceTypeName(int trCode) => trCode switch
    {
        1 => "Satınalma Faturası",
        2 => "Perakende Satış İade Faturası",
        3 => "Toptan Satış İade Faturası",
        4 => "Alınan Hizmet Faturası",
        5 => "Alınan Proforma Fatura",
        6 => "Satınalma İade Faturası",
        7 => "Perakende Satış Faturası",
        8 => "Toptan Satış Faturası",
        9 => "Verilen Hizmet Faturası",
        10 => "Verilen Proforma Fatura",
        11 => "Verilen Vade Farkı Faturası",
        12 => "Alınan Vade Farkı Faturası",
        13 => "Alınan Fiyat Farkı Faturası",
        14 => "Verilen Fiyat Farkı Faturası",
        26 => "Müstahsil Makbuzu",
        _ => "Diğer"
    };

    /// <summary>Purchase-side invoice types that reduce what is owed to the supplier.</summary>
    public static bool IsReturnInvoice(int trCode) => trCode == 6;

    /// <summary>ITEMS.CARDTYPE.</summary>
    public static string MaterialCardTypeName(int cardType) => cardType switch
    {
        1 => "Ticari Mal",
        2 => "Karma Koli",
        3 => "Depozitolu Mal",
        4 => "Sabit Kıymet",
        10 => "Hammadde",
        11 => "Yarı Mamul",
        12 => "Mamul",
        13 => "Tükletim Malı",
        _ => "Diğer"
    };

    /// <summary>SRVCARD.CARDTYPE.</summary>
    public static string ServiceCardTypeName(int cardType) => cardType switch
    {
        1 => "Alınan Hizmet",
        2 => "Verilen Hizmet",
        _ => "Diğer"
    };

    /// <summary>CLCARD.CARDTYPE.</summary>
    public static string AccountCardTypeName(int cardType) => cardType switch
    {
        1 => "Alıcı",
        2 => "Satıcı",
        3 => "Alıcı + Satıcı",
        4 => "Grup Şirketi",
        _ => "Diğer"
    };
}
