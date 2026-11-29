 
namespace SorteFederation.Builders.Endpoints;
public sealed record DashboardSeriesPoint(string Label, decimal Value);
public sealed record RenderedDashboardWidget(Guid Id, string Key, string Type, string Title, int SortOrder,
    object? Value, IReadOnlyList<DashboardSeriesPoint> Series, IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows);

public sealed class DashboardRuntimeEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints) => MapDashboardRuntimeEndpoints(endpoints);

public static IEndpointRouteBuilder MapDashboardRuntimeEndpoints(IEndpointRouteBuilder e)
    {
        e.MapGet("/dashboards/{dashboardId:guid}/runtime", async (Guid dashboardId, Guid tenantId,
            ClaimsPrincipal user, BuilderDbContext db, TenantRecordService records,
            BuilderAuthorizationService authorization, FormRuntimeService forms, CancellationToken token) =>
        {
            var dashboard = await db.Dashboards.AsNoTracking().SingleOrDefaultAsync(x => x.Id == dashboardId && x.TenantId == tenantId, token);
            if (dashboard is null) return Results.NotFound();
            var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == dashboard.ApplicationId && x.TenantId == tenantId, token);
            if (application is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanView(user, application)) return Results.Forbid();
            var definitions = await db.Objects.AsNoTracking().Where(x => x.ApplicationId == dashboard.ApplicationId && x.TenantId == tenantId).Select(x => new { x.Id, x.Key, x.Name }).ToListAsync(token);
            var objects = new List<object>();
            var readableObjectIds = new HashSet<Guid>();
            foreach (var definition in definitions)
            {
                try { await authorization.EnsureObjectAccess(tenantId, definition.Id, "read", user, token); }
                catch (UnauthorizedAccessException) { continue; }
                readableObjectIds.Add(definition.Id);
                var count = (await records.Query(tenantId, definition.Id, null, token)).Count;
                objects.Add(new { definition.Id, definition.Key, definition.Name, RecordCount = count });
            }
            var widgets = await db.DashboardWidgets.AsNoTracking().Where(x => x.DashboardId == dashboard.Id && x.TenantId == tenantId).OrderBy(x => x.SortOrder).Select(x => new { x.Id, x.Key, x.Type, x.ConfigurationJson, x.SortOrder }).ToListAsync(token);
            var renderedWidgets = new List<RenderedDashboardWidget>();
            foreach (var widget in widgets)
            {
                var title = ReadTitle(widget.ConfigurationJson, widget.Key);
                if (!TryConfiguration(widget.ConfigurationJson, out var objectId, out var metricField,
                        out var groupByField, out var tableFields, out var filters) ||
                    !readableObjectIds.Contains(objectId))
                {
                    renderedWidgets.Add(EmptyWidget(widget.Id, widget.Key, widget.Type, widget.SortOrder, title));
                    continue;
                }

                if ((metricField is not null && !await forms.CanReadFieldAsync(tenantId, objectId, metricField, user, token)) ||
                    (groupByField is not null && !await forms.CanReadFieldAsync(tenantId, objectId, groupByField, user, token)))
                {
                    renderedWidgets.Add(EmptyWidget(widget.Id, widget.Key, widget.Type, widget.SortOrder, title));
                    continue;
                }

                var readableTableFields = new List<string>();
                foreach (var field in tableFields)
                    if (await forms.CanReadFieldAsync(tenantId, objectId, field, user, token)) readableTableFields.Add(field);
                if (widget.Type.Equals("table", StringComparison.OrdinalIgnoreCase) && readableTableFields.Count == 0)
                {
                    renderedWidgets.Add(EmptyWidget(widget.Id, widget.Key, widget.Type, widget.SortOrder, title));
                    continue;
                }

                var filterFieldsReadable = true;
                foreach (var filter in filters)
                {
                    if (await forms.CanReadFieldAsync(tenantId, objectId, filter.Field, user, token)) continue;
                    filterFieldsReadable = false;
                    break;
                }
                if (!filterFieldsReadable)
                {
                    renderedWidgets.Add(EmptyWidget(widget.Id, widget.Key, widget.Type, widget.SortOrder, title));
                    continue;
                }

                var recordsForWidget = DashboardWidgetFilters.Apply(
                    await records.Query(tenantId, objectId, null, token), filters);
                if (widget.Type.Equals("table", StringComparison.OrdinalIgnoreCase))
                {
                    var rows = recordsForWidget.Take(100).Select(record => (IReadOnlyDictionary<string, string?>)
                        readableTableFields.ToDictionary(field => field, field => ReadText(record.DataJson, field), StringComparer.OrdinalIgnoreCase)).ToArray();
                    renderedWidgets.Add(new RenderedDashboardWidget(widget.Id, widget.Key, widget.Type, title,
                        widget.SortOrder, null, [], readableTableFields, rows));
                }
                else if (widget.Type.Equals("bar-chart", StringComparison.OrdinalIgnoreCase) && metricField is not null && groupByField is not null)
                {
                    var series = recordsForWidget.GroupBy(record => ReadText(record.DataJson, groupByField) ?? "(empty)")
                        .Select(group => new DashboardSeriesPoint(group.Key.Length > 120 ? group.Key[..120] : group.Key,
                            group.Sum(record => ReadNumber(record.DataJson, metricField) ?? 0)))
                        .OrderByDescending(point => point.Value).Take(50).ToArray();
                    renderedWidgets.Add(new RenderedDashboardWidget(widget.Id, widget.Key, widget.Type, title,
                        widget.SortOrder, null, series, [], []));
                }
                else if (widget.Type.Equals("record-count", StringComparison.OrdinalIgnoreCase))
                    renderedWidgets.Add(new RenderedDashboardWidget(widget.Id, widget.Key, widget.Type, title,
                        widget.SortOrder, recordsForWidget.Count, [], [], []));
                else if (new[] { "sum", "average", "min", "max" }.Contains(widget.Type, StringComparer.OrdinalIgnoreCase) && metricField is not null)
                {
                    var values = recordsForWidget.Select(x => ReadNumber(x.DataJson, metricField)).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
                    var result = widget.Type.Equals("sum", StringComparison.OrdinalIgnoreCase) ? values.Sum() : widget.Type.Equals("average", StringComparison.OrdinalIgnoreCase) ? values.Length == 0 ? 0 : values.Average() : widget.Type.Equals("min", StringComparison.OrdinalIgnoreCase) ? values.Length == 0 ? 0 : values.Min() : values.Length == 0 ? 0 : values.Max();
                    renderedWidgets.Add(new RenderedDashboardWidget(widget.Id, widget.Key, widget.Type, title,
                        widget.SortOrder, result, [], [], []));
                }
                else
                    renderedWidgets.Add(EmptyWidget(widget.Id, widget.Key, widget.Type, widget.SortOrder, title));
            }
            return Results.Ok(new { dashboard.Id, dashboard.Key, dashboard.Name, dashboard.LayoutJson, objects, widgets, renderedWidgets });
        }).RequireAuthorization().WithTags("Dashboard Runtime");
        return e;
    }

    private static bool TryConfiguration(string configurationJson, out Guid objectId,
        out string? metricField, out string? groupByField, out IReadOnlyList<string> tableFields,
        out IReadOnlyList<DashboardWidgetFilter> filters)
    {
        objectId = Guid.Empty;
        metricField = null;
        groupByField = null;
        tableFields = [];
        filters = [];
        try
        {
            using var document = JsonDocument.Parse(configurationJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("objectId", out var id) || id.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(id.GetString(), out objectId)) return false;
            if (document.RootElement.TryGetProperty("field", out var field))
            {
                if (field.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(field.GetString())) return false;
                metricField = field.GetString();
            }
            if (document.RootElement.TryGetProperty("groupBy", out var groupBy))
            {
                if (groupBy.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(groupBy.GetString())) return false;
                groupByField = groupBy.GetString();
            }
            if (document.RootElement.TryGetProperty("fields", out _))
                tableFields = DashboardWidgetFilters.ParseTableFields(document.RootElement);
            filters = DashboardWidgetFilters.Parse(document.RootElement);
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException) { return false; }
    }

    private static decimal? ReadNumber(string json, string field)
    {
        using var document = JsonDocument.Parse(json);
        var property = document.RootElement.ValueKind == JsonValueKind.Object
            ? document.RootElement.EnumerateObject().FirstOrDefault(item => string.Equals(item.Name, field, StringComparison.OrdinalIgnoreCase))
            : default;
        return property.Name is not null && property.Value.TryGetDecimal(out var number) ? number : null;
    }

    private static string? ReadText(string json, string field)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
        var property = document.RootElement.EnumerateObject().FirstOrDefault(item =>
            string.Equals(item.Name, field, StringComparison.OrdinalIgnoreCase));
        if (property.Name is null || property.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var text = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : property.Value.ToString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static RenderedDashboardWidget EmptyWidget(Guid id, string key, string type, int sortOrder, string title) =>
        new(id, key, type, title, sortOrder, null, [], [], []);

    private static string ReadTitle(string configurationJson, string fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(configurationJson);
            if (!document.RootElement.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String) return fallback;
            var value = title.GetString();
            return !string.IsNullOrWhiteSpace(value) && value.Length <= 120 ? value : fallback;
        }
        catch (JsonException) { return fallback; }
    }
}
