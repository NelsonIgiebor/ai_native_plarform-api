using System.Globalization;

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
    public async Task<DynamicQueryResponse> Query(DynamicQueryRequest request, CancellationToken token, ClaimsPrincipal? executionUser = null)
    {
        var page = Math.Max(request.Page, 1);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var user = executionUser ?? accessor.HttpContext?.User ?? new ClaimsPrincipal();

        await authorization.EnsureObjectAccess(request.TenantId, request.ObjectId, "read", user, token);
        var canonicalFields = await EnsureQueryFieldsAllowed(request, user, token);

        await using var db = await factory.CreateAsync(request.TenantId, token);
        var grantScope = await authorization.GetRecordGrantScope(request.TenantId, request.ObjectId, "read", user, token);
        var (filterSql, filterParameters) = BuildFilterSql(request.Filters, canonicalFields);

        var queryParameters = new List<NpgsqlParameter>
        {
            new("tenantId", NpgsqlDbType.Uuid) { Value = request.TenantId },
            new("objectId", NpgsqlDbType.Uuid) { Value = request.ObjectId }
        };
        queryParameters.AddRange(filterParameters);

        if (grantScope is not null)
        {
            filterSql += " AND EXISTS (SELECT 1 FROM builders.\"Permissions\" AS p " +
                         "JOIN builders.\"PermissionGrants\" AS g ON g.\"PermissionId\" = p.\"Id\" " +
                         "WHERE p.\"TenantId\" = @tenantId AND p.\"ApplicationId\" = @grantApplicationId " +
                         "AND p.\"ResourceType\" = 'object' AND p.\"Action\" = 'read' " +
                         "AND p.\"ObjectId\" = @objectId AND p.\"RecordId\" = r.\"Id\" " +
                         "AND g.\"TenantId\" = @tenantId AND ((g.\"SubjectType\" = 'user' AND @grantUserId IS NOT NULL AND lower(g.\"SubjectId\") = @grantUserId) " +
                         "OR (g.\"SubjectType\" = 'group' AND lower(g.\"SubjectId\") = ANY (@grantGroups)) " +
                         "OR (g.\"SubjectType\" = 'role' AND lower(g.\"SubjectId\") = ANY (@grantRoles))))";
            queryParameters.Add(new NpgsqlParameter("grantApplicationId", NpgsqlDbType.Uuid) { Value = grantScope.ApplicationId });
            queryParameters.Add(new NpgsqlParameter("grantUserId", NpgsqlDbType.Text) { Value = (object?)grantScope.UserId ?? DBNull.Value });
            queryParameters.Add(new NpgsqlParameter("grantGroups", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = grantScope.Groups });
            queryParameters.Add(new NpgsqlParameter("grantRoles", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = grantScope.Roles });
        }

        var selectSql = $"SELECT r.* FROM builders_runtime.\"Records\" AS r " +
                        $"WHERE r.\"TenantId\" = @tenantId AND r.\"ObjectId\" = @objectId{filterSql}";
        var sortField = string.IsNullOrWhiteSpace(request.SortField)
            ? null
            : canonicalFields.GetValueOrDefault(request.SortField, request.SortField);
        var filterHash = CreateQueryHash(request, sortField);
        var cursor = request.Cursor is null ? null : DecodeCursor(request.Cursor, request, sortField, filterHash);
        var responsePage = cursor is null ? page : cursor.Page + 1;
        var total = request.IncludeTotal
            ? await db.Records.FromSqlRaw(selectSql, queryParameters.ToArray()).AsNoTracking().CountAsync(token)
            : 0;

        var pageSql = selectSql;
        var pageParameters = queryParameters.ToList();
        if (cursor is not null)
        {
            pageParameters.Add(new NpgsqlParameter("cursorId", NpgsqlDbType.Uuid) { Value = cursor.LastId });
            if (sortField is null)
            {
                pageSql += " AND r.\"Id\" > @cursorId";
            }
            else
            {
                pageParameters.Add(new NpgsqlParameter("sortField", NpgsqlDbType.Text) { Value = sortField });
                pageParameters.Add(new NpgsqlParameter("cursorValue", NpgsqlDbType.Text) { Value = cursor.LastValue });
                var comparison = request.Descending ? "<" : ">";
                pageSql += $" AND (COALESCE(r.\"DataJson\" ->> @sortField, '') {comparison} @cursorValue " +
                           $"OR (COALESCE(r.\"DataJson\" ->> @sortField, '') = @cursorValue AND r.\"Id\" > @cursorId))";
            }
        }
        if (sortField is not null)
        {
            if (!pageParameters.Any(parameter => parameter.ParameterName == "sortField"))
                pageParameters.Add(new NpgsqlParameter("sortField", NpgsqlDbType.Text) { Value = sortField });
            pageSql += $" ORDER BY COALESCE(r.\"DataJson\" ->> @sortField, '') {(request.Descending ? "DESC" : "ASC")}, r.\"Id\" ASC";
        }
        else
        {
            pageSql += " ORDER BY r.\"Id\" ASC";
        }

        pageParameters.Add(new NpgsqlParameter("pageSize", NpgsqlDbType.Integer) { Value = pageSize + 1 });
        pageSql += " LIMIT @pageSize";
        if (cursor is null)
        {
            var offset = ((long)page - 1) * pageSize;
            pageParameters.Add(new NpgsqlParameter("pageOffset", NpgsqlDbType.Bigint) { Value = offset });
            pageSql += " OFFSET @pageOffset";
        }

        var items = await db.Records
            .FromSqlRaw(pageSql, pageParameters.ToArray())
            .AsNoTracking()
            .ToListAsync(token);

        var hasMore = items.Count > pageSize;
        if (hasMore) items.RemoveAt(items.Count - 1);
        await forms.FilterReadableRecordsAsync(items, request.TenantId, user, token);
        var nextCursor = hasMore && items.Count > 0
            ? EncodeCursor(new QueryCursor(request.TenantId, request.ObjectId, filterHash, sortField, request.Descending, responsePage,
                GetSortValue(items[^1], sortField), items[^1].Id))
            : null;
        return new(items, total, responsePage, pageSize, hasMore, nextCursor, request.IncludeTotal);
    }

    /// <summary>
    /// Creates a deterministic SHA-256 hash for a dynamic query.
    /// </summary>
    /// <param name="request">The dynamic query request whose tenant, object, filters, and sort direction are included in the hash.</param>
    /// <param name="sortField">The field used to sort the query.</param>
    /// <returns>A hexadecimal SHA-256 hash representing the query shape.</returns>
    private static string CreateQueryHash(DynamicQueryRequest request, string? sortField)
    {
        var queryShape = JsonSerializer.Serialize(new
        {
            request.TenantId,
            request.ObjectId,
            request.Filters,
            SortField = sortField,
            request.Descending
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(queryShape)));
    }

    /// <summary>
    /// Encodes a query cursor into a URL-safe Base64 string.
    /// </summary>
    /// <remarks>The Base64 padding characters are removed and the <c>+</c> and <c>/</c> characters are
    /// replaced with <c>-</c> and <c>_</c>, respectively.</remarks>
    /// <param name="cursor">The query cursor to serialize.</param>
    /// <returns>The serialized, Base64-encoded, URL-safe cursor.</returns>
    private static string EncodeCursor(QueryCursor cursor) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(cursor))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static QueryCursor DecodeCursor(string encoded, DynamicQueryRequest request, string? sortField, string filterHash)
    {
        try
        {
            var base64 = encoded.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            var cursor = JsonSerializer.Deserialize<QueryCursor>(Convert.FromBase64String(base64));
            if (cursor is not null && cursor.TenantId == request.TenantId && cursor.ObjectId == request.ObjectId &&
                cursor.QueryHash == filterHash && cursor.SortField == sortField && cursor.Descending == request.Descending)
                return cursor;
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            // Report malformed or stale cursors using the same client-facing validation error.
        }

        throw new ArgumentException("The pagination cursor is invalid or does not match this query.", nameof(request));
    }

    /// <summary>
    /// Gets the sortable string value of the specified field from a builder record.
    /// </summary>
    /// <remarks>Returns an empty string when <paramref name="sortField" /> is null or the property is missing
    /// or null.</remarks>
    /// <param name="record">The builder record containing the JSON data.</param>
    /// <param name="sortField">The name of the JSON property to read as the sort value.</param>
    /// <returns>The field's string value or raw JSON text; otherwise, an empty string.</returns>
    private static string GetSortValue(BuilderRecord record, string? sortField)
    {
        if (sortField is null) return string.Empty;
        using var document = JsonDocument.Parse(record.DataJson);
        if (!document.RootElement.TryGetProperty(sortField, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return string.Empty;
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();
    }

    /// <summary>
    /// Represents the tenant, query, sorting, and pagination state used to resume a dynamic query.
    /// </summary>
    /// <param name="TenantId">The identifier of the tenant that owns the query.</param>
    /// <param name="ObjectId">The identifier of the object being queried.</param>
    /// <param name="QueryHash">The hash identifying the query definition.</param>
    /// <param name="SortField">The field used to sort query results, or null when sorting is not applied.</param>
    /// <param name="Descending">Whether query results are sorted in descending order.</param>
    /// <param name="Page">The zero-based page number represented by this cursor.</param>
    /// <param name="LastValue">The sort value of the last record from the current page.</param>
    /// <param name="LastId">The identifier of the last record from the current page.</param>
    private sealed record QueryCursor(Guid TenantId, Guid ObjectId, string QueryHash, string? SortField,
        bool Descending, int Page, string LastValue, Guid LastId);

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
