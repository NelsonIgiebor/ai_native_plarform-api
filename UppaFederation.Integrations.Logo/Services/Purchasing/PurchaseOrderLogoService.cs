using System.Globalization;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using RestSharp;
using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Purchasing;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Purchasing;
using UppaFederation.Integrations.Logo.Responses.Token;

namespace UppaFederation.Integrations.Logo.Services.Purchasing;

/// <summary>
/// Purchase orders: read with SQL (ORFICHE + ORFLINE, TRCODE = 1) and created through Logo REST (/purchaseOrders).
/// Creating is idempotent per platform reference, which is written to DOCTRACKINGNR and looked up before every create.
/// </summary>
public class PurchaseOrderLogoService : PurchasingLogoServiceBase
{
    private const int NoteFieldLength = 50;
    private const int NoteFieldCount = 4;
    private const int LineNoteLength = 250;

    /// <summary>Striped locks: two creates with the same platform reference never run at the same time in this process.</summary>
    private static readonly SemaphoreSlim[] CreateLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly LogoPurchasingOptions purchasing;

    public PurchaseOrderLogoService(ILogoSettingProvider logoSettingProvider, IOptions<LogoOptions> options, ILogger<PurchaseOrderLogoService> logger)
        : base(logoSettingProvider, logger)
    {
        purchasing = options.Value.Purchasing;
    }

    // ---- Read ----

    public Task<BaseLogoResponse<PurchaseOrderLogoResponse>> GetOrdersAsync(GetPurchaseOrderLogoRequest request) =>
        ListAsync<DocumentHeaderRow, PurchaseOrderLogoResponse>(request, s =>
        {
            var query = OrderQuery(s);
            if (!request.IncludeCancelled) query.BaseFilters.Add("O.CANCELLED = 0");
            LogoSql.AddLike(query.Filters, query.Parameters, "O.FICHENO", "Number", Trimmed(request.Number));
            LogoSql.AddEquals(query.Filters, query.Parameters, "O.DOCTRACKINGNR", "PlatformReference", Trimmed(request.PlatformReference));
            LogoSql.AddEquals(query.Filters, query.Parameters, "O.DOCODE", "DocumentNumber", Trimmed(request.DocumentNumber));
            LogoSql.AddEquals(query.Filters, query.Parameters, "C.CODE", "SupplierCode", Trimmed(request.SupplierCode));
            LogoSql.AddEquals(query.Filters, query.Parameters, "O.CLIENTREF", "SupplierId", request.SupplierId);
            LogoSql.AddEquals(query.Filters, query.Parameters, "O.STATUS", "Status", request.Status);
            LogoSql.AddDateRange(query.Filters, query.Parameters, "O.DATE_", request.DateFrom, request.DateTo);
            if (request.OpenOnly)
                query.Filters.Add($"EXISTS (SELECT 1 FROM {LogoSql.PeriodTable(s, "ORFLINE")} AS OL WITH (NOLOCK) WHERE OL.ORDFICHEREF = O.LOGICALREF AND {OpenLine("OL")})");
            // Receipts against an order change its lines, not the header's modified date: re-read open orders (OpenOnly) to track them.
            LogoSql.AddChangedSince(query.Filters, query.Parameters, "O", request.ModifiedSince);
            return query;
        }, MapOrder, (connection, s, orders) => request.IncludeLines ? AddLinesAsync(connection, s, orders) : Task.CompletedTask);

    public async Task<BaseLogoResponse<PurchaseOrderLogoResponse>> GetOrderAsync(int id, GetPurchaseOrderLogoRequest request)
    {
        ById(request);
        var list = await ListAsync<DocumentHeaderRow, PurchaseOrderLogoResponse>(request, s =>
        {
            var query = OrderQuery(s);
            LogoSql.AddEquals(query.Filters, query.Parameters, "O.LOGICALREF", "Id", id);
            return query;
        }, MapOrder, (connection, s, orders) => AddLinesAsync(connection, s, orders));
        return ToSingle(list, $"Purchase order {id} not found in period {request.PeriodNumber?.ToString() ?? "(configured)"}.");
    }

    /// <summary>A material or service line that still expects deliveries.</summary>
    private static string OpenLine(string alias) =>
        $"{alias}.LINETYPE IN ({LogoCodes.LineTypeMaterial}, {LogoCodes.LineTypeService}) AND {alias}.CLOSED = 0 AND {alias}.AMOUNT > {alias}.SHIPPEDAMOUNT";

    private static ListQuery OrderQuery(GetTokenLogoResponse s)
    {
        var query = new ListQuery
        {
            Select = $@"SELECT O.*, C.CODE AS SupplierCode, C.DEFINITION_ AS SupplierTitle,
                    (SELECT TOP (1) P.CODE FROM {LogoSql.Table(s, "PAYPLANS")} AS P WITH (NOLOCK) WHERE P.LOGICALREF = O.PAYDEFREF) AS PaymentPlanCode,
                    (SELECT COUNT(*) FROM {LogoSql.PeriodTable(s, "ORFLINE")} AS OL WITH (NOLOCK) WHERE OL.ORDFICHEREF = O.LOGICALREF AND {OpenLine("OL")}) AS OpenLineCount,
                    {LogoSql.ChangedAt("O")} AS ChangedAt",
            From = $" FROM {LogoSql.PeriodTable(s, "ORFICHE")} AS O WITH (NOLOCK) LEFT JOIN {LogoSql.Table(s, "CLCARD")} AS C WITH (NOLOCK) ON C.LOGICALREF = O.CLIENTREF",
            OrderBy = "O.LOGICALREF"
        };
        query.BaseFilters.Add($"O.TRCODE = {LogoCodes.PurchaseOrderTrCode}");
        return query;
    }

    private static PurchaseOrderLogoResponse MapOrder(DocumentHeaderRow r, GetTokenLogoResponse s) => new()
    {
        FirmNumber = s.FirmNumber,
        PeriodNumber = s.PeriodNumber,
        Id = r.LOGICALREF,
        Number = r.FICHENO,
        Date = LogoSql.WithPackedTime(r.DATE_, r.TIME_),
        DocumentNumber = r.DOCODE,
        PlatformReference = r.DOCTRACKINGNR,
        SpecialCode = r.SPECODE,
        AuthCode = r.CYPHCODE,
        SupplierId = r.CLIENTREF,
        SupplierCode = r.SupplierCode,
        SupplierTitle = r.SupplierTitle,
        WarehouseNumber = r.SOURCEINDEX,
        DivisionNumber = r.BRANCH,
        DepartmentNumber = r.DEPARTMENT,
        Status = r.STATUS,
        StatusName = LogoCodes.OrderStatusName(r.STATUS),
        IsCancelled = r.CANCELLED == 1,
        PaymentPlanCode = r.PaymentPlanCode,
        GrossTotal = r.GROSSTOTAL,
        DiscountTotal = r.TOTALDISCOUNTS,
        VatTotal = r.TOTALVAT,
        NetTotal = r.NETTOTAL,
        CurrencyType = r.TRCURR,
        ExchangeRate = r.TRRATE,
        Note = Join(r.GENEXP1, r.GENEXP2, r.GENEXP3, r.GENEXP4),
        OpenLineCount = r.OpenLineCount,
        IsCompleted = r.OpenLineCount == 0 && r.CANCELLED != 1,
        UpdatedAt = r.ChangedAt
    };

    private static async Task AddLinesAsync(SqlConnection connection, GetTokenLogoResponse s, List<PurchaseOrderLogoResponse> orders)
    {
        if (orders.Count == 0) return;
        var lines = await LogoSql.QueryByIdsAsync<DocumentLineRow>(connection, $@"
            SELECT L.*,
                   COALESCE(I.CODE, SV.CODE) AS ItemCode,
                   COALESCE(I.NAME, SV.DEFINITION_) AS ItemName,
                   U.CODE AS UnitCode
            FROM {LogoSql.PeriodTable(s, "ORFLINE")} AS L WITH (NOLOCK)
            LEFT JOIN {LogoSql.Table(s, "ITEMS")} AS I WITH (NOLOCK) ON L.LINETYPE IN ({LogoSql.IntList(LogoCodes.ItemLineTypes)}) AND I.LOGICALREF = L.STOCKREF
            LEFT JOIN {LogoSql.Table(s, "SRVCARD")} AS SV WITH (NOLOCK) ON L.LINETYPE = {LogoCodes.LineTypeService} AND SV.LOGICALREF = L.STOCKREF
            LEFT JOIN {LogoSql.Table(s, "UNITSETL")} AS U WITH (NOLOCK) ON U.LOGICALREF = L.UOMREF
            WHERE L.ORDFICHEREF IN @Ids
            ORDER BY L.ORDFICHEREF, L.LOGICALREF", orders.Select(o => o.Id), s.CommandTimeoutSeconds);

        var byOrder = lines.ToLookup(l => l.ORDFICHEREF);
        foreach (var order in orders)
        {
            var number = 0;
            order.Lines = byOrder[order.Id].Select(l => new PurchaseOrderLineLogoResponse
            {
                Id = l.LOGICALREF,
                OrderId = l.ORDFICHEREF,
                LineNumber = l.LINENO_ > 0 ? l.LINENO_ : ++number,
                LineType = l.LINETYPE,
                LineTypeName = LogoCodes.LineTypeName(l.LINETYPE),
                ItemId = l.STOCKREF,
                ItemCode = l.ItemCode,
                ItemName = l.ItemName,
                Quantity = l.AMOUNT,
                ReceivedQuantity = l.SHIPPEDAMOUNT,
                RemainingQuantity = l.CLOSED == 1 ? 0 : Math.Max(0, l.AMOUNT - l.SHIPPEDAMOUNT),
                UnitCode = l.UnitCode,
                Price = l.PRICE,
                Total = l.TOTAL,
                DiscountRate = l.DISCPER,
                VatRate = l.VAT,
                VatAmount = l.VATAMNT,
                VatBase = l.VATMATRAH,
                NetTotal = l.LINENET,
                WarehouseNumber = l.SOURCEINDEX,
                DueDate = l.DUEDATE,
                IsClosed = l.CLOSED == 1,
                Note = l.LINEEXP
            }).ToList();
        }
    }

    // ---- Create ----

    public async Task<BaseLogoResponse<PurchaseOrderLogoResponse>> CreateOrderAsync(AddPurchaseOrderLogoRequest request)
    {
        var response = new BaseLogoResponse<PurchaseOrderLogoResponse>();
        var reference = Trimmed(request.PlatformReference);

        var errors = ValidateShape(request, reference);
        if (errors.Count > 0) return Rejected(response, errors);

        var setting = logoSettingProvider.GetDbSetting(request.FirmNumber, null);
        if (!setting.IsSuccessful)
        {
            response.Message = setting.Message;
            return response;
        }
        var settings = setting.Data;

        var sent = false;
        var gate = CreateLocks[(int)((uint)StringComparer.Ordinal.GetHashCode($"{settings.FirmNumber}|{reference}") % (uint)CreateLocks.Length)];
        await gate.WaitAsync();
        try
        {
            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync();

            // 1. Same reference already in Logo: return that order, create nothing.
            var maxReferenceLength = await ReferenceMaxLengthAsync(connection, settings);
            if (maxReferenceLength is null)
            {
                response.Message = $"{LogoSql.PeriodTable(settings, "ORFICHE")}.DOCTRACKINGNR was not found. Check the firm and period settings.";
                return response;
            }
            if (reference!.Length > maxReferenceLength)
                return Rejected(response, new List<string> { $"PlatformReference is longer than {maxReferenceLength} characters (Logo DOCTRACKINGNR)." });

            var existing = await FindByReferenceAsync(connection, settings, reference);
            if (existing is not null)
            {
                if (!string.Equals(existing.SupplierCode, request.SupplierCode!.Trim(), StringComparison.OrdinalIgnoreCase))
                    return Rejected(response, new List<string>
                    {
                        $"PlatformReference '{reference}' is already used by Logo purchase order {existing.Number} of supplier {existing.SupplierCode}."
                    });
                return await ExistingAsync(response, existing.Id, settings, alreadyExisted: true,
                    $"Bu platform referansıyla Logo'da {existing.Number} numaralı sipariş zaten var; yeni sipariş oluşturulmadı.");
            }

            // 2. Check codes, units and warehouses before calling Logo, so the user gets every problem at once.
            var plan = await PrepareAsync(connection, settings, request, errors);
            if (errors.Count > 0 || plan is null) return Rejected(response, errors);

            // 3. Create through Logo REST.
            var token = await logoSettingProvider.GetLogoSettingAsync(settings.FirmNumber, null);
            if (!token.IsSuccessful)
            {
                response.Message = "Logo REST oturumu açılamadı: " + token.Message;
                return response;
            }

            var body = BuildBody(request, reference, plan);
            using var client = CreateRestClient(token.Data.ApiUrl, TimeSpan.FromSeconds(Math.Max(10, purchasing.CreateTimeoutSeconds)));
            var rest = new RestRequest("/purchaseOrders", Method.Post);
            rest.AddHeader("Authorization", $"Bearer {token.Data.access_token}");
            rest.AddStringBody(body.ToString(Newtonsoft.Json.Formatting.None), ContentType.Json);
            sent = true;
            var result = await client.ExecuteAsync(rest);

            if (result.IsSuccessful)
            {
                var createdId = CreatedId(result.Content);
                var created = createdId > 0 ? createdId : (await FindByReferenceAsync(connection, settings, reference))?.Id ?? 0;
                if (created > 0)
                    return await ExistingAsync(response, created, settings, alreadyExisted: false,
                        "Satın alma siparişi Logo'ya aktarıldı.");

                response.IsSuccessful = true;
                response.Message = "Logo siparişi kaydetti ancak kayıt numarası okunamadı; siparişi platform referansıyla sorgulayın.";
                response.Data = new PurchaseOrderLogoResponse { FirmNumber = settings.FirmNumber, PeriodNumber = settings.PeriodNumber, PlatformReference = reference };
                return response;
            }

            // 4. Failure or no answer: the order may still have been written. Look before reporting an error.
            var afterFailure = await FindByReferenceAsync(connection, settings, reference);
            if (afterFailure is not null)
                return await ExistingAsync(response, afterFailure.Id, settings, alreadyExisted: false,
                    "Logo hata döndürdü ancak sipariş oluşmuş; oluşan sipariş döndürüldü.");

            if (result.ResponseStatus != ResponseStatus.Completed || result.StatusCode == 0)
            {
                logger.LogWarning("Logo REST purchase order create got no answer ({Status}): {Error}", result.ResponseStatus, result.ErrorMessage);
                response.Message = "Logo REST'ten yanıt alınamadı ve sipariş Logo'da bulunamadı. Aynı platform referansıyla yeniden göndermek güvenlidir: sipariş oluşmuşsa yenisi açılmaz.";
                response.AddError(result.ErrorMessage ?? result.ResponseStatus.ToString());
                return response;
            }

            var (message, details) = LogoRestErrors.Extract(result.StatusCode, result.Content, result.ErrorMessage);
            logger.LogWarning("Logo REST rejected purchase order {Reference}: HTTP {Status} {Message}", reference, (int)result.StatusCode, message);
            response.Message = "Logo siparişi kabul etmedi: " + message;
            response.AddErrorRange(details);
            return response;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Creating Logo purchase order {Reference} failed", reference);
            response.Message = sent
                ? e.Message + " Sipariş Logo'da oluşmuş olabilir; aynı platform referansıyla yeniden göndermek güvenlidir."
                : e.Message;
            return response;
        }
        finally
        {
            gate.Release();
        }
    }

    private static List<string> ValidateShape(AddPurchaseOrderLogoRequest request, string? reference)
    {
        var errors = new List<string>();
        if (reference is null) errors.Add("PlatformReference is required.");
        if (Trimmed(request.SupplierCode) is null) errors.Add("SupplierCode is required.");
        if (request.Status is { } status && !LogoCodes.OrderStatuses.Contains(status))
            errors.Add("Status must be 1 (öneri), 2 (sevkedilemez) or 4 (sevkedilebilir).");
        if (request.Lines is null || request.Lines.Count == 0)
        {
            errors.Add("At least one line is required.");
            return errors;
        }
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            var at = $"Lines[{i}]";
            if (line is null) { errors.Add($"{at} is empty."); continue; }
            if (line.Type != LogoCodes.LineTypeMaterial && line.Type != LogoCodes.LineTypeService)
                errors.Add($"{at}.Type must be 0 (material) or 4 (service).");
            if (Trimmed(line.Code) is null) errors.Add($"{at}.Code is required.");
            if (line.Quantity <= 0) errors.Add($"{at}.Quantity must be greater than zero.");
            if (line.Price < 0) errors.Add($"{at}.Price cannot be negative.");
            if (line.VatRate is < 0 or > 100) errors.Add($"{at}.VatRate must be between 0 and 100.");
        }
        return errors;
    }

    private static BaseLogoResponse<PurchaseOrderLogoResponse> Rejected(BaseLogoResponse<PurchaseOrderLogoResponse> response, List<string> errors)
    {
        response.IsSuccessful = false;
        response.Message = errors.Count == 1
            ? "Sipariş Logo'ya gönderilmedi: " + errors[0]
            : $"Sipariş Logo'ya gönderilmedi: {errors.Count} sorun var.";
        response.AddErrorRange(errors);
        return response;
    }

    private async Task<BaseLogoResponse<PurchaseOrderLogoResponse>> ExistingAsync(
        BaseLogoResponse<PurchaseOrderLogoResponse> response, int id, GetTokenLogoResponse settings, bool alreadyExisted, string message)
    {
        var read = await GetOrderAsync(id, new GetPurchaseOrderLogoRequest { FirmNumber = settings.FirmNumber, PeriodNumber = settings.PeriodNumber });
        response.IsSuccessful = true;
        response.Message = message;
        if (read.IsSuccessful)
        {
            response.Data = read.Data;
            response.Data.AlreadyExisted = alreadyExisted;
        }
        else
        {
            // The order exists in Logo; a failed read-back must not look like a failed create (callers would retry).
            response.Data = new PurchaseOrderLogoResponse
            {
                FirmNumber = settings.FirmNumber,
                PeriodNumber = settings.PeriodNumber,
                Id = id,
                AlreadyExisted = alreadyExisted
            };
            response.AddError("Sipariş okunamadı: " + read.Message);
        }
        return response;
    }

    private sealed class ExistingOrderRow
    {
        public int Id { get; set; }
        public string? Number { get; set; }
        public string? SupplierCode { get; set; }
    }

    private static async Task<ExistingOrderRow?> FindByReferenceAsync(SqlConnection connection, GetTokenLogoResponse s, string reference) =>
        await connection.QueryFirstOrDefaultAsync<ExistingOrderRow>($@"
            SELECT TOP (1) O.LOGICALREF AS Id, O.FICHENO AS Number, C.CODE AS SupplierCode
            FROM {LogoSql.PeriodTable(s, "ORFICHE")} AS O WITH (NOLOCK)
            LEFT JOIN {LogoSql.Table(s, "CLCARD")} AS C WITH (NOLOCK) ON C.LOGICALREF = O.CLIENTREF
            WHERE O.TRCODE = {LogoCodes.PurchaseOrderTrCode} AND O.CANCELLED = 0 AND O.DOCTRACKINGNR = @Reference
            ORDER BY O.LOGICALREF", new { Reference = reference }, commandTimeout: s.CommandTimeoutSeconds);

    /// <summary>
    /// Characters DOCTRACKINGNR can hold. Logo sizes text columns with room for a terminator, so one less than the
    /// column length is used. Null when the column (or the period table) does not exist.
    /// </summary>
    private static async Task<int?> ReferenceMaxLengthAsync(SqlConnection connection, GetTokenLogoResponse s)
    {
        var length = await connection.ExecuteScalarAsync<int?>(
            "SELECT COL_LENGTH(@Table, 'DOCTRACKINGNR')", new { Table = LogoSql.PeriodTable(s, "ORFICHE") }, commandTimeout: s.CommandTimeoutSeconds);
        return length is null ? null : Math.Max(1, length.Value - 1);
    }

    // ---- Preparing the Logo document ----

    private sealed class CardRow
    {
        public int LOGICALREF { get; set; }
        public string? CODE { get; set; }
        public int ACTIVE { get; set; }
        public int CARDTYPE { get; set; }
        public int UNITSETREF { get; set; }
        public decimal VAT { get; set; }
    }

    private sealed record PreparedLine(AddPurchaseOrderLineLogoRequest Source, string Code, string UnitCode, decimal Conversion1, decimal Conversion2,
        decimal VatRate, int WarehouseNumber);

    private sealed record PreparedOrder(string SupplierCode, int WarehouseNumber, int DivisionNumber, int DepartmentNumber, int Status, List<PreparedLine> Lines);

    private async Task<PreparedOrder?> PrepareAsync(SqlConnection connection, GetTokenLogoResponse s, AddPurchaseOrderLogoRequest request, List<string> errors)
    {
        var timeout = s.CommandTimeoutSeconds;

        // Supplier
        var supplierCode = request.SupplierCode!.Trim();
        var supplier = await connection.QueryFirstOrDefaultAsync<CardRow>(
            $"SELECT TOP (1) CL.LOGICALREF, CL.CODE, CL.ACTIVE, CL.CARDTYPE FROM {LogoSql.Table(s, "CLCARD")} AS CL WITH (NOLOCK) WHERE CL.CODE = @Code",
            new { Code = supplierCode }, commandTimeout: timeout);
        if (supplier is null) errors.Add($"Supplier {supplierCode} was not found in Logo firm {s.FirmNumber}.");
        else if (supplier.ACTIVE != 0) errors.Add($"Supplier {supplierCode} is passive in Logo.");
        else if (!purchasing.SupplierTypes().Contains(supplier.CARDTYPE))
            errors.Add($"Account {supplierCode} is not a supplier (card type {supplier.CARDTYPE}: {LogoCodes.AccountCardTypeName(supplier.CARDTYPE)}).");

        // Warehouses, divisions, departments
        var warehouses = (await connection.QueryAsync<int>(
            "SELECT NR FROM L_CAPIWHOUSE WITH (NOLOCK) WHERE FIRMNR = @Firm", new { Firm = s.FirmNumber }, commandTimeout: timeout)).ToHashSet();
        var defaultWarehouse = request.WarehouseNumber
            ?? purchasing.DefaultWarehouseNumber
            ?? s.WarehouseNumbers.Where(w => w >= 0).Cast<int?>().FirstOrDefault()
            ?? 0;
        if (!warehouses.Contains(defaultWarehouse)) errors.Add($"Warehouse {defaultWarehouse} does not exist in Logo firm {s.FirmNumber}.");

        var division = request.DivisionNumber ?? 0;
        if (request.DivisionNumber is not null &&
            !await ExistsAsync(connection, "SELECT COUNT(*) FROM L_CAPIDIV WITH (NOLOCK) WHERE FIRMNR = @Firm AND NR = @Nr", s.FirmNumber, division, timeout))
            errors.Add($"Division {division} does not exist in Logo firm {s.FirmNumber}.");

        var department = request.DepartmentNumber ?? 0;
        if (request.DepartmentNumber is not null &&
            !await ExistsAsync(connection, "SELECT COUNT(*) FROM L_CAPIDEPT WITH (NOLOCK) WHERE FIRMNR = @Firm AND NR = @Nr", s.FirmNumber, department, timeout))
            errors.Add($"Department {department} does not exist in Logo firm {s.FirmNumber}.");

        if (Trimmed(request.PaymentPlanCode) is { } paymentPlan &&
            await connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {LogoSql.Table(s, "PAYPLANS")} WITH (NOLOCK) WHERE CODE = @Code",
                new { Code = paymentPlan }, commandTimeout: timeout) == 0)
            errors.Add($"Payment plan {paymentPlan} does not exist in Logo firm {s.FirmNumber}.");

        // Cards
        var materialCodes = request.Lines.Where(l => l.Type == LogoCodes.LineTypeMaterial).Select(l => l.Code!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var serviceCodes = request.Lines.Where(l => l.Type == LogoCodes.LineTypeService).Select(l => l.Code!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var materials = materialCodes.Count == 0 ? new List<CardRow>() : (await connection.QueryAsync<CardRow>(
            $"SELECT I.LOGICALREF, I.CODE, I.ACTIVE, I.CARDTYPE, I.UNITSETREF, I.VAT FROM {LogoSql.Table(s, "ITEMS")} AS I WITH (NOLOCK) WHERE I.CODE IN @Codes",
            new { Codes = materialCodes }, commandTimeout: timeout)).ToList();
        var services = serviceCodes.Count == 0 ? new List<CardRow>() : (await connection.QueryAsync<CardRow>(
            $"SELECT S.LOGICALREF, S.CODE, S.ACTIVE, S.CARDTYPE, S.UNITSETREF, S.VAT FROM {LogoSql.Table(s, "SRVCARD")} AS S WITH (NOLOCK) WHERE S.CODE IN @Codes",
            new { Codes = serviceCodes }, commandTimeout: timeout)).ToList();

        var unitSetIds = materials.Concat(services).Select(c => c.UNITSETREF).Where(id => id > 0).Distinct().ToList();
        var units = unitSetIds.Count == 0 ? new List<UnitLineRow>() : await LogoSql.QueryByIdsAsync<UnitLineRow>(connection,
            $"SELECT L.* FROM {LogoSql.Table(s, "UNITSETL")} AS L WITH (NOLOCK) WHERE L.UNITSETREF IN @Ids", unitSetIds, timeout);
        var itemUnits = materials.Count == 0 ? new List<ItemUnitRow>() : await LogoSql.QueryByIdsAsync<ItemUnitRow>(connection,
            $"SELECT A.* FROM {LogoSql.Table(s, "ITMUNITA")} AS A WITH (NOLOCK) WHERE A.ITEMREF IN @Ids", materials.Select(m => m.LOGICALREF), timeout);

        var lines = new List<PreparedLine>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            var at = $"Lines[{i}]";
            var code = line.Code!.Trim();
            var isService = line.Type == LogoCodes.LineTypeService;
            var card = (isService ? services : materials).FirstOrDefault(c => string.Equals(c.CODE, code, StringComparison.OrdinalIgnoreCase));
            var kind = isService ? "Service" : "Material";
            if (card is null) { errors.Add($"{at}: {kind} {code} was not found in Logo."); continue; }
            if (card.ACTIVE != 0) { errors.Add($"{at}: {kind} {code} is passive in Logo."); continue; }
            if (!isService && purchasing.ExcludedMaterialTypes().Contains(card.CARDTYPE))
            {
                errors.Add($"{at}: {code} is a material class, not a material.");
                continue;
            }

            var setUnits = units.Where(u => u.UNITSETREF == card.UNITSETREF).ToList();
            var requestedUnit = Trimmed(line.UnitCode);
            var unit = requestedUnit is null
                ? setUnits.FirstOrDefault(u => u.MAINUNIT == 1)
                : setUnits.FirstOrDefault(u => string.Equals(u.CODE, requestedUnit, StringComparison.OrdinalIgnoreCase));
            if (unit is null)
            {
                errors.Add(requestedUnit is null
                    ? $"{at}: {code} has no main unit in Logo."
                    : $"{at}: unit {requestedUnit} is not in the unit set of {code} ({string.Join(", ", setUnits.Select(u => u.CODE))}).");
                continue;
            }

            // Item-specific conversion (ITMUNITA) wins over the unit set's factors.
            var itemUnit = isService ? null : itemUnits.FirstOrDefault(a => a.ITEMREF == card.LOGICALREF && a.UNITLINEREF == unit.LOGICALREF);
            var conversion1 = itemUnit?.CONVFACT1 ?? unit.CONVFACT1;
            var conversion2 = itemUnit?.CONVFACT2 ?? unit.CONVFACT2;
            if (conversion1 <= 0 || conversion2 <= 0) { conversion1 = 1; conversion2 = 1; }

            var warehouse = line.WarehouseNumber ?? defaultWarehouse;
            if (line.WarehouseNumber is not null && !warehouses.Contains(warehouse))
                errors.Add($"{at}: warehouse {warehouse} does not exist in Logo firm {s.FirmNumber}.");

            lines.Add(new PreparedLine(line, card.CODE ?? code, unit.CODE ?? requestedUnit ?? "", conversion1, conversion2,
                line.VatRate ?? card.VAT, warehouse));
        }

        if (errors.Count > 0) return null;
        return new PreparedOrder(supplierCode, defaultWarehouse, division, department, request.Status ?? purchasing.OrderStatus, lines);
    }

    private static async Task<bool> ExistsAsync(SqlConnection connection, string sql, int firm, int nr, int timeout) =>
        await connection.ExecuteScalarAsync<int>(sql, new { Firm = firm, Nr = nr }, commandTimeout: timeout) > 0;

    /// <summary>Logo REST ORDER_SLIP for /purchaseOrders. Built with exact field names (RestSharp's JSON serializer would camel-case them).</summary>
    private static JObject BuildBody(AddPurchaseOrderLogoRequest request, string reference, PreparedOrder plan)
    {
        var date = request.Date ?? DateTime.Now;
        var body = new JObject
        {
            ["NUMBER"] = Trimmed(request.Number) ?? "~",
            ["DATE"] = LogoDate(date),
            ["TIME"] = PackTime(date),
            ["DOC_NUMBER"] = Trimmed(request.DocumentNumber) ?? "",
            ["DOC_TRACK_NR"] = reference,
            ["ARP_CODE"] = plan.SupplierCode,
            ["SOURCE_WH"] = plan.WarehouseNumber,
            ["DIVISION"] = plan.DivisionNumber,
            ["DEPARTMENT"] = plan.DepartmentNumber,
            ["AUXIL_CODE"] = Trimmed(request.SpecialCode) ?? "",
            ["AUTH_CODE"] = Trimmed(request.AuthCode) ?? "",
            ["PAYMENT_CODE"] = Trimmed(request.PaymentPlanCode) ?? "",
            ["ORDER_STATUS"] = plan.Status
        };

        var note = Trimmed(request.Note) ?? "";
        for (var i = 0; i < NoteFieldCount; i++)
        {
            var start = i * NoteFieldLength;
            body[$"NOTES{i + 1}"] = start < note.Length ? note.Substring(start, Math.Min(NoteFieldLength, note.Length - start)) : "";
        }

        var items = new JArray();
        foreach (var line in plan.Lines)
        {
            var item = new JObject
            {
                ["TYPE"] = line.Source.Type,
                ["MASTER_CODE"] = line.Code,
                ["QUANTITY"] = line.Source.Quantity,
                ["PRICE"] = line.Source.Price,
                ["VAT_RATE"] = line.VatRate,
                ["UNIT_CODE"] = line.UnitCode,
                ["UNIT_CONV1"] = line.Conversion1,
                ["UNIT_CONV2"] = line.Conversion2,
                ["SOURCE_WH"] = line.WarehouseNumber,
                ["DIVISION"] = plan.DivisionNumber,
                ["DEPARTMENT"] = plan.DepartmentNumber,
                ["TRANS_DESCRIPTION"] = Truncate(Trimmed(line.Source.Note) ?? "", LineNoteLength)
            };
            if (line.Source.DueDate is { } dueDate) item["DUE_DATE"] = LogoDate(dueDate);
            items.Add(item);
        }
        body["TRANSACTIONS"] = new JObject { ["items"] = items };
        return body;
    }

    private static int CreatedId(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return 0;
        try
        {
            return JToken.Parse(content) is JObject obj &&
                   obj.GetValue("INTERNAL_REFERENCE", StringComparison.OrdinalIgnoreCase) is JValue value &&
                   int.TryParse(Convert.ToString(value.Value, CultureInfo.InvariantCulture), out var id)
                ? id
                : 0;
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return 0;
        }
    }

    private static string LogoDate(DateTime value) => value.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss", CultureInfo.InvariantCulture);

    private static long PackTime(DateTime value) => value.Hour * 16777216L + value.Minute * 65536L + value.Second * 256L;

    private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];
}
