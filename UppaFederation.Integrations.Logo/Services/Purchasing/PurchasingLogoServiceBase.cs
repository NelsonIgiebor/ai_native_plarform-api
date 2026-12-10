using Dapper;
using Microsoft.Data.SqlClient;
using UppaFederation.Integrations.Logo.Providers;
using UppaFederation.Integrations.Logo.Requests.Base;
using UppaFederation.Integrations.Logo.Responses.Base;
using UppaFederation.Integrations.Logo.Responses.Token;

namespace UppaFederation.Integrations.Logo.Services.Purchasing;

/// <summary>One list query: SELECT part, FROM part (with joins), filters and a stable ORDER BY.</summary>
public sealed class ListQuery
{
    public required string Select { get; init; }
    /// <summary>Starts with " FROM ".</summary>
    public required string From { get; init; }
    /// <summary>Stable order for paging, e.g. "O.LOGICALREF".</summary>
    public required string OrderBy { get; init; }
    /// <summary>Define "all records" (Total).</summary>
    public List<string> BaseFilters { get; } = new();
    /// <summary>Request filters (FilteredTotal).</summary>
    public List<string> Filters { get; } = new();
    public DynamicParameters Parameters { get; } = new();
}

/// <summary>Shared list/get plumbing for the SQL read endpoints of the purchase side.</summary>
public abstract class PurchasingLogoServiceBase : BaseLogoService
{
    protected readonly ILogger logger;

    protected PurchasingLogoServiceBase(ILogoSettingProvider logoSettingProvider, ILogger logger) : base(logoSettingProvider)
    {
        this.logger = logger;
    }

    /// <summary>
    /// Runs a paged list query and maps the rows. Total counts BaseFilters only, FilteredTotal all filters;
    /// ServerTime is read first so it can be passed as ModifiedSince on the next incremental call.
    /// </summary>
    protected async Task<BaseLogoResponse<TOut>> ListAsync<TRow, TOut>(
        BaseLogoRequest request,
        Func<GetTokenLogoResponse, ListQuery> build,
        Func<TRow, GetTokenLogoResponse, TOut> map,
        Func<SqlConnection, GetTokenLogoResponse, List<TOut>, Task>? enrich = null)
        where TOut : class, new()
    {
        var response = new BaseLogoResponse<TOut>();
        var setting = GetDbSetting(request);
        if (!setting.IsSuccessful)
        {
            response.Message = setting.Message;
            return response;
        }

        var settings = setting.Data;
        try
        {
            LogoSql.LimitTake(request);
            var query = build(settings);
            var allFilters = query.BaseFilters.Concat(query.Filters).ToList();
            var timeout = settings.CommandTimeoutSeconds;

            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync();
            response.ServerTime = await LogoSql.ServerTimeAsync(connection);

            var rows = await connection.QueryAsync<TRow>(
                query.Select + query.From + LogoSql.Where(allFilters) + LogoSql.Paging(query.OrderBy, request, query.Parameters),
                query.Parameters, commandTimeout: timeout);
            response.Total = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*)" + query.From + LogoSql.Where(query.BaseFilters), query.Parameters, commandTimeout: timeout);
            response.FilteredTotal = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*)" + query.From + LogoSql.Where(allFilters), query.Parameters, commandTimeout: timeout);

            var list = rows.Select(row => map(row, settings)).ToList();
            if (enrich is not null) await enrich(connection, settings, list);

            response.DataList = list;
            response.IsSuccessful = true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Logo read failed (firm {Firm}, period {Period})", settings.FirmNumber, settings.PeriodNumber);
            response.Message = e.Message;
        }
        return response;
    }

    /// <summary>Turns a one-row list result into a single-record response; no row is a failure with <paramref name="notFound"/>.</summary>
    protected static BaseLogoResponse<TOut> ToSingle<TOut>(BaseLogoResponse<TOut> list, string notFound) where TOut : class, new()
    {
        var response = new BaseLogoResponse<TOut>
        {
            IsSuccessful = list.IsSuccessful,
            Message = list.Message,
            ServerTime = list.ServerTime
        };
        response.AddErrorRange(list.Errors);
        if (!list.IsSuccessful) return response;

        var item = list.DataList?.FirstOrDefault();
        if (item is null)
        {
            response.IsSuccessful = false;
            response.Message = notFound;
            return response;
        }
        response.Data = item;
        response.Total = response.FilteredTotal = 1;
        return response;
    }

    /// <summary>Request used to read one record by id: no paging, inactive records included.</summary>
    protected static T ById<T>(T request) where T : BaseLogoRequest
    {
        request.Skip = 0;
        request.Take = 1;
        request.ModifiedSince = null;
        request.IncludeInactive = true;
        return request;
    }

    protected static string Join(params string?[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    protected static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
