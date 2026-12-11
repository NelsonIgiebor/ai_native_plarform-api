using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace UppaFederation.Builders.Services;

/// <summary>
/// Provides authorized dynamic queries for tenant runtime records.
/// </summary>
/// <remarks>Queries are restricted to the tenant and records the current user is authorized to read.</remarks>
/// <param name="factory">Creates tenant-specific database contexts.</param>
/// <param name="authorization">Enforces object access and record-level read permissions.</param>
/// <param name="forms">Filters records according to field-level readability.</param>
/// <param name="metadata">Provides metadata used to validate query fields.</param>
/// <param name="accessor">Provides access to the current HTTP context.</param>
public sealed class DynamicQueryService(
    TenantRuntimeContextFactory factory,
    BuilderAuthorizationService authorization,
    FormRuntimeService forms,
    BuilderDbContext metadata,
    IHttpContextAccessor accessor)
{
   /// <summary>
   /// Queries records using tenant, object, filter, sorting, and pagination settings.
   /// </summary>
   /// <remarks>Results are limited to records the user can read.</remarks>
   /// <param name="request">The dynamic query criteria.</param>
   /// <param name="token">The cancellation token.</param>
   /// <param name="executionUser">The user executing the query; uses the HTTP context user when omitted.</param>
   /// <returns>The matching records and the total record count.</returns>
    public async Task<DynamicQueryResponse> Query(
        DynamicQueryRequest request,
        CancellationToken token,
        ClaimsPrincipal? executionUser = null)
    {
        var page = Math.Max(request.Page, 1);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var user = executionUser ?? accessor.HttpContext?.User ?? new ClaimsPrincipal();

        await authorization.EnsureObjectAccess(request.TenantId, request.ObjectId, "read", user, token);
        var canonicalFields = await EnsureQueryFieldsAllowed(request, user, token);

        await using var db = await factory.CreateAsync(request.TenantId, token);
        var allowedIds = await authorization.RecordGrantIds(request.TenantId, request.ObjectId, "read", user, token);
        var (filterSql, filterParameters) = BuildFilterSql(request.Filters, canonicalFields);

        if (allowedIds is not null)
        {
            filterParameters.Add(new NpgsqlParameter("allowedRecordIds", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
            {
                Value = allowedIds
            });
            filterSql += " AND r.\"Id\" = ANY (@allowedRecordIds)";
        }

        var selectSql = $"SELECT r.* FROM builders_runtime.\"Records\" AS r " +
                        $"WHERE r.\"TenantId\" = @tenantId AND r.\"ObjectId\" = @objectId{filterSql}";

        var queryParameters = new List<NpgsqlParameter>
        {
            new("tenantId", NpgsqlDbType.Uuid) { Value = request.TenantId },
            new("objectId", NpgsqlDbType.Uuid) { Value = request.ObjectId }
        };
        queryParameters.AddRange(filterParameters);

        var total = await db.Records
            .FromSqlRaw(selectSql, queryParameters.ToArray())
            .AsNoTracking()
            .CountAsync(token);

        var offset = ((long)page - 1) * pageSize;
        var pageSql = selectSql;
        var pageParameters = queryParameters.ToList();
        if (!string.IsNullOrWhiteSpace(request.SortField))
        {
            pageParameters.Add(new NpgsqlParameter("sortField", NpgsqlDbType.Text)
            {
                Value = canonicalFields.GetValueOrDefault(request.SortField, request.SortField)
            });
            pageSql += $" ORDER BY COALESCE(r.\"DataJson\" ->> @sortField, '') {(request.Descending ? "DESC" : "ASC")}, r.\"Id\" ASC";
        }
        else
        {
            pageSql += " ORDER BY r.\"Id\" ASC";
        }

        pageParameters.Add(new NpgsqlParameter("pageSize", NpgsqlDbType.Integer) { Value = pageSize });
        pageParameters.Add(new NpgsqlParameter("pageOffset", NpgsqlDbType.Bigint) { Value = offset });
        pageSql += " LIMIT @pageSize OFFSET @pageOffset";

        var items = await db.Records
            .FromSqlRaw(pageSql, pageParameters.ToArray())
            .AsNoTracking()
            .ToListAsync(token);

        await forms.FilterReadableRecordsAsync(items, request.TenantId, user, token);
        return new(items, total, page, pageSize);
    }

    /// <summary>
    /// Validates that the requested query fields are searchable and readable by the current user.
    /// </summary>
    /// <param name="request">The dynamic query request containing the fields and tenant and object identifiers.</param>
    /// <param name="user">The claims principal requesting the query.</param>
    /// <param name="token">The token used to cancel the asynchronous metadata lookup.</param>
    /// <returns>A dictionary mapping the requested field names to their canonical metadata keys.</returns>
    /// <exception cref="ArgumentException">Thrown when one or more requested fields are not marked as searchable.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the requested fields are restricted or unreadable by the current user.</exception>
    private async Task<Dictionary<string, string>> EnsureQueryFieldsAllowed(
        DynamicQueryRequest request,
        ClaimsPrincipal user,
        CancellationToken token)
    {
        var selectedFields = (request.Filters?.Select(filter => filter.Field) ?? [])
            .Append(request.SortField ?? string.Empty)
            .Where(field => !string.IsNullOrWhiteSpace(field))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (selectedFields.Length == 0)
            return new(StringComparer.OrdinalIgnoreCase);

        var definitions = await metadata.Fields.AsNoTracking()
            .Where(field => field.TenantId == request.TenantId && field.ObjectId == request.ObjectId)
            .ToListAsync(token);
        var definitionsByKey = definitions.ToDictionary(field => field.Key, StringComparer.OrdinalIgnoreCase);
        var canonicalFields = selectedFields.ToDictionary(
            field => field,
            field => definitionsByKey.TryGetValue(field, out var definition) ? definition.Key : field,
            StringComparer.OrdinalIgnoreCase);

        if (BuilderRoleNames.IsSystemAdmin(user) || user.IsInRole(BuilderRoleNames.TenantAdmin))
            return canonicalFields;

        var searchableFields = definitions.Where(field => field.Searchable)
            .ToDictionary(field => field.Key, StringComparer.OrdinalIgnoreCase);
        if (selectedFields.Any(field => !searchableFields.ContainsKey(field)))
            throw new ArgumentException("One or more query fields are not searchable.");

        var restrictedFields = user.Claims
            .Where(claim => claim.Type == "builder_field_read" &&
                            claim.Value.StartsWith(request.ObjectId + ":", StringComparison.OrdinalIgnoreCase))
            .Select(claim => claim.Value[(request.ObjectId.ToString().Length + 1)..])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (selectedFields.Any(field =>
                restrictedFields.Count > 0 && !restrictedFields.Contains(field) ||
                !FormRuntimeService.CanReadField(searchableFields[field], user)))
            throw new UnauthorizedAccessException("The query references a field that the current user cannot read.");

        return canonicalFields;
    }

    /// <summary>
    /// Builds PostgreSQL WHERE SQL and bound parameters for dynamic filters.
    /// </summary>
    /// <remarks>Unsupported operators and invalid numeric or IN values produce an always-false
    /// clause.</remarks>
    /// <param name="filters">The filters to translate into SQL clauses.</param>
    /// <param name="canonicalFields">The mapping of filter field names to canonical database field names.</param>
    /// <returns>A tuple containing the prefixed WHERE SQL and the parameters to bind.</returns>
    private static (string WhereSql, List<NpgsqlParameter> Parameters) BuildFilterSql(
        IReadOnlyList<DynamicFilter>? filters,
        IReadOnlyDictionary<string, string> canonicalFields)
    {
        var clauses = new List<string>();
        var parameters = new List<NpgsqlParameter>();
        if (filters is null)
            return (string.Empty, parameters);

        for (var index = 0; index < filters.Count; index++)
        {
            var filter = filters[index];
            var fieldParameter = $"field{index}";
            var valueParameter = $"value{index}";
            var fieldName = canonicalFields.GetValueOrDefault(filter.Field, filter.Field);
            var valueSql = $"(r.\"DataJson\" ->> @{fieldParameter})";
            parameters.Add(new NpgsqlParameter(fieldParameter, NpgsqlDbType.Text) { Value = fieldName });

            switch (filter.Operator.ToLowerInvariant())
            {
                case "eq" when filter.Value is null:
                    // The previous JSON comparison never treated a JSON null as equal to a missing/null request value.
                    clauses.Add("FALSE");
                    break;
                case "eq":
                    clauses.Add($"lower({valueSql}) = lower(@{valueParameter})");
                    parameters.Add(new NpgsqlParameter(valueParameter, NpgsqlDbType.Text) { Value = filter.Value! });
                    break;
                case "contains":
                    clauses.Add($"{valueSql} ILIKE @{valueParameter} ESCAPE E'\\\\'");
                    var escaped = (filter.Value ?? string.Empty)
                        .Replace("\\", "\\\\", StringComparison.Ordinal)
                        .Replace("%", "\\%", StringComparison.Ordinal)
                        .Replace("_", "\\_", StringComparison.Ordinal);
                    parameters.Add(new NpgsqlParameter(valueParameter, NpgsqlDbType.Text) { Value = $"%{escaped}%" });
                    break;
                case "in":
                    var values = (filter.Value ?? string.Empty)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(value => value.ToLowerInvariant())
                        .ToArray();
                    if (values.Length == 0)
                    {
                        clauses.Add("FALSE");
                    }
                    else
                    {
                        clauses.Add($"lower({valueSql}) = ANY (@{valueParameter})");
                        parameters.Add(new NpgsqlParameter(valueParameter, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values });
                    }
                    break;
                case "gt":
                case "gte":
                case "lt":
                case "lte":
                    if (!decimal.TryParse(filter.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var expected))
                    {
                        clauses.Add("FALSE");
                        break;
                    }

                    var numericSql = $"CASE WHEN replace(trim({valueSql}), ',', '') ~ '^[+-]?([0-9]+(\\.[0-9]*)?|\\.[0-9]+)$' " +
                                     $"THEN replace(trim({valueSql}), ',', '')::numeric END";
                    var comparison = filter.Operator.ToLowerInvariant() switch
                    {
                        "gt" => ">",
                        "gte" => ">=",
                        "lt" => "<",
                        _ => "<="
                    };
                    clauses.Add($"{numericSql} {comparison} @{valueParameter}");
                    parameters.Add(new NpgsqlParameter(valueParameter, NpgsqlDbType.Numeric) { Value = expected });
                    break;
                default:
                    clauses.Add("FALSE");
                    break;
            }
        }

        return (clauses.Count == 0 ? string.Empty : " AND " + string.Join(" AND ", clauses), parameters);
    }
}
