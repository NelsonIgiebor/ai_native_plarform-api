using UppaFederation.Integrations.Logo.Requests.Base;
using UppaFederation.Integrations.Logo.Responses.Token;
using Dapper;
using Microsoft.Data.SqlClient;

namespace UppaFederation.Integrations.Logo.Services;

/// <summary>
/// Shared building blocks for Logo list queries: parameterized filters, paging, totals and
/// "changed since" filtering. Caller input must never be concatenated into SQL text.
/// </summary>
internal static class LogoSql
{
    /// <summary>
    /// Last change time of a Logo card row. Logo keeps the date and the time of day in separate
    /// columns (CAPIBLOCK_MODIFIEDDATE + HOUR/MIN/SEC); rows that were never modified fall back to
    /// the creation time. The value is on the Logo SQL Server's local clock.
    /// </summary>
    public static string ChangedAt(string alias) =>
        "COALESCE(" +
        $"DATEADD(SECOND, ISNULL({alias}.CAPIBLOCK_MODIFIEDHOUR, 0) * 3600 + ISNULL({alias}.CAPIBLOCK_MODIFIEDMIN, 0) * 60 + ISNULL({alias}.CAPIBLOCK_MODIFIEDSEC, 0), CAST(CAST({alias}.CAPIBLOCK_MODIFIEDDATE AS date) AS datetime)), " +
        $"DATEADD(SECOND, ISNULL({alias}.CAPIBLOCK_CREATEDHOUR, 0) * 3600 + ISNULL({alias}.CAPIBLOCK_CREATEDMIN, 0) * 60 + ISNULL({alias}.CAPIBLOCK_CREATEDSEC, 0), CAST(CAST({alias}.CAPIBLOCK_CREADEDDATE AS date) AS datetime)))";

    public static void AddLike(List<string> filters, DynamicParameters parameters, string column, string name, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        filters.Add($"{column} LIKE '%' + @{name} + '%'");
        parameters.Add(name, value);
    }

    public static void AddChangedSince(List<string> filters, DynamicParameters parameters, string alias, DateTime? modifiedSince)
    {
        if (modifiedSince is null) return;
        filters.Add($"{ChangedAt(alias)} >= @ModifiedSince");
        parameters.Add("ModifiedSince", modifiedSince.Value);
    }

    public static string Where(IEnumerable<string> filters)
    {
        var list = filters.ToList();
        return list.Count == 0 ? "" : " WHERE " + string.Join(" AND ", list);
    }

    /// <summary>
    /// Stable ORDER BY plus OFFSET/FETCH. Skip = 0 and Take = 0 keep the previous "return everything"
    /// behavior (now ordered).
    /// </summary>
    public static string Paging(string orderBy, BaseLogoRequest request, DynamicParameters parameters)
    {
        if (request.Skip <= 0 && request.Take <= 0) return $" ORDER BY {orderBy}";
        parameters.Add("Skip", Math.Max(0, request.Skip));
        var sql = $" ORDER BY {orderBy} OFFSET @Skip ROWS";
        if (request.Take > 0)
        {
            parameters.Add("Take", request.Take);
            sql += " FETCH NEXT @Take ROWS ONLY";
        }
        return sql;
    }

    /// <summary>Logo SQL Server's current time, read before the list query so no change falls between two syncs.</summary>
    public static Task<DateTime> ServerTimeAsync(SqlConnection connection) =>
        connection.ExecuteScalarAsync<DateTime>("SELECT GETDATE()");

    // ---- Table names. Firm and period numbers come from validated settings (integers), never from callers. ----

    /// <summary>Firm table, e.g. LG_001_ITEMS.</summary>
    public static string Table(GetTokenLogoResponse settings, string name) => $"LG_{settings.StrFirmNr}_{name}";

    /// <summary>Period table, e.g. LG_001_01_ORFICHE.</summary>
    public static string PeriodTable(GetTokenLogoResponse settings, string name) => $"LG_{settings.StrFirmNr}_{settings.StrPeriodNr}_{name}";

    /// <summary>Period view, e.g. LV_001_01_GNTOTST.</summary>
    public static string PeriodView(GetTokenLogoResponse settings, string name) => $"LV_{settings.StrFirmNr}_{settings.StrPeriodNr}_{name}";

    /// <summary>Integers written into SQL text (IN lists of codes from configuration).</summary>
    public static string IntList(IEnumerable<int> values)
    {
        var list = values.Distinct().ToList();
        return list.Count == 0 ? "-2147483648" : string.Join(",", list);
    }

    // ---- Filters ----

    public static void AddEquals(List<string> filters, DynamicParameters parameters, string column, string name, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        filters.Add($"{column} = @{name}");
        parameters.Add(name, value);
    }

    public static void AddEquals(List<string> filters, DynamicParameters parameters, string column, string name, int? value)
    {
        if (value is null) return;
        filters.Add($"{column} = @{name}");
        parameters.Add(name, value.Value);
    }

    public static void AddDateRange(List<string> filters, DynamicParameters parameters, string column, DateTime? from, DateTime? to)
    {
        if (from is not null)
        {
            filters.Add($"{column} >= @DateFrom");
            parameters.Add("DateFrom", from.Value.Date);
        }
        if (to is not null)
        {
            // Inclusive end date: everything before the next day.
            filters.Add($"{column} < @DateTo");
            parameters.Add("DateTo", to.Value.Date.AddDays(1));
        }
    }

    /// <summary>New endpoints never return unbounded lists: Take defaults to 100 and is capped at 1000.</summary>
    public static void LimitTake(BaseLogoRequest request, int defaultTake = 100, int maxTake = 1000)
    {
        if (request.Skip < 0) request.Skip = 0;
        if (request.Take <= 0) request.Take = defaultTake;
        if (request.Take > maxTake) request.Take = maxTake;
    }

    /// <summary>Runs a query with an "IN @Ids" filter in chunks, below SQL Server's parameter limit.</summary>
    public static async Task<List<T>> QueryByIdsAsync<T>(SqlConnection connection, string sql, IEnumerable<int> ids, int commandTimeout)
    {
        var result = new List<T>();
        foreach (var chunk in ids.Distinct().Chunk(1000))
            result.AddRange(await connection.QueryAsync<T>(sql, new { Ids = chunk }, commandTimeout: commandTimeout));
        return result;
    }

    /// <summary>Logo stores the time of a document in TIME_ as hour * 2^24 + minute * 2^16 + second * 2^8.</summary>
    public static DateTime? WithPackedTime(DateTime? date, long packedTime)
    {
        if (date is null) return null;
        var hour = (int)(packedTime >> 24) & 0xFF;
        var minute = (int)(packedTime >> 16) & 0xFF;
        var second = (int)(packedTime >> 8) & 0xFF;
        if (hour > 23 || minute > 59 || second > 59) return date.Value.Date;
        return date.Value.Date.AddHours(hour).AddMinutes(minute).AddSeconds(second);
    }
}
