using System.Text.Json;
using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Services;

public sealed record ParsedReportDefinition(
    IReadOnlyList<DynamicFilter>? Filters,
    string? SortField,
    bool Descending,
    int Page,
    int PageSize);

public static class ReportDefinitionService
{
    private static readonly HashSet<string> SupportedOperators = new(StringComparer.OrdinalIgnoreCase)
        { "eq", "contains", "in", "gt", "gte", "lt", "lte" };

    public static ParsedReportDefinition Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || System.Text.Encoding.UTF8.GetByteCount(json) > 100_000)
            throw new ArgumentException("Report definition is required and must be no larger than 100 KB.");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Report definition must be a JSON object.");

            IReadOnlyList<DynamicFilter>? filters = null;
            if (root.TryGetProperty("filters", out var filterArray))
            {
                if (filterArray.ValueKind != JsonValueKind.Array || filterArray.GetArrayLength() > 50)
                    throw new ArgumentException("Report filters must be an array with no more than 50 entries.");
                var parsed = new List<DynamicFilter>();
                foreach (var filter in filterArray.EnumerateArray())
                {
                    if (filter.ValueKind != JsonValueKind.Object ||
                        !filter.TryGetProperty("field", out var fieldValue) || fieldValue.ValueKind != JsonValueKind.String ||
                        !filter.TryGetProperty("operator", out var operatorValue) || operatorValue.ValueKind != JsonValueKind.String)
                        throw new ArgumentException("Each report filter requires a field and operator.");
                    var field = fieldValue.GetString()?.Trim() ?? string.Empty;
                    var operation = operatorValue.GetString()?.Trim() ?? string.Empty;
                    if (field.Length is 0 or > 200 || !SupportedOperators.Contains(operation))
                        throw new ArgumentException("Report filters contain an invalid field or unsupported operator.");
                    if (!filter.TryGetProperty("value", out var filterValue) ||
                        filterValue.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                        throw new ArgumentException("Each report filter requires a scalar comparison value.");
                    var value = filterValue.ToString();
                    if (value?.Length > 4000) throw new ArgumentException("Report filter values cannot exceed 4,000 characters.");
                    parsed.Add(new(field, operation, value));
                }
                filters = parsed;
            }

            string? sortField = null;
            if (root.TryGetProperty("sortField", out var sortValue))
            {
                if (sortValue.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    throw new ArgumentException("Report sortField must be a string.");
                sortField = sortValue.GetString()?.Trim();
                if (sortField?.Length > 200) throw new ArgumentException("Report sortField cannot exceed 200 characters.");
            }
            var descending = false;
            if (root.TryGetProperty("descending", out var descendingValue))
            {
                if (descendingValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException("Report descending must be a boolean.");
                descending = descendingValue.GetBoolean();
            }
            var page = ReadBoundedInteger(root, "page", 1, 1_000_000, 1);
            var pageSize = ReadBoundedInteger(root, "pageSize", 1, 200, 50);
            return new(filters, sortField, descending, page, pageSize);
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("Report definition must be valid JSON.", exception);
        }
    }

    public static void ValidateFields(ParsedReportDefinition definition, IEnumerable<BuilderField> fields)
    {
        var requiredFields = (definition.Filters?.Select(filter => filter.Field) ?? [])
            .Append(definition.SortField ?? string.Empty)
            .Where(field => !string.IsNullOrWhiteSpace(field))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var key in requiredFields)
        {
            var field = fields.FirstOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));
            if (field is null || !field.Searchable)
                throw new ArgumentException($"Report references missing or non-searchable field '{key}'.");
            var numericComparison = definition.Filters?.Any(filter =>
                string.Equals(filter.Field, key, StringComparison.OrdinalIgnoreCase) &&
                filter.Operator.ToLowerInvariant() is "gt" or "gte" or "lt" or "lte") == true;
            if (numericComparison && field.Type is not (BuilderFieldType.Integer or BuilderFieldType.Decimal))
                throw new ArgumentException($"Report uses a numeric comparison on nonnumeric field '{key}'.");
            if (numericComparison && definition.Filters!.Where(filter =>
                    string.Equals(filter.Field, key, StringComparison.OrdinalIgnoreCase) &&
                    filter.Operator.ToLowerInvariant() is "gt" or "gte" or "lt" or "lte")
                .Any(filter => !decimal.TryParse(filter.Value, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out _)))
                throw new ArgumentException($"Report uses a nonnumeric comparison value for field '{key}'.");
        }
    }

    private static int ReadBoundedInteger(JsonElement root, string propertyName, int minimum, int maximum, int fallback)
    {
        if (!root.TryGetProperty(propertyName, out var value)) return fallback;
        if (!value.TryGetInt32(out var parsed) || parsed < minimum || parsed > maximum)
            throw new ArgumentException($"Report {propertyName} must be between {minimum} and {maximum}.");
        return parsed;
    }
}
