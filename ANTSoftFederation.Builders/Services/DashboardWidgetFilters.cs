using System.Text.Json;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Data.Enums;

namespace SorteFederation.Builders.Services;

public sealed record DashboardWidgetFilter(string Field, string Operator, string Value);

public static class DashboardWidgetFilters
{
    private static readonly HashSet<string> Operators = ["eq", "neq", "contains", "gt", "gte", "lt", "lte"];
    public static bool IsGroupField(BuilderFieldType type) => type is BuilderFieldType.Text or
        BuilderFieldType.Boolean or BuilderFieldType.Date or BuilderFieldType.DateTime or
        BuilderFieldType.SelectionBox or BuilderFieldType.Checkbox or BuilderFieldType.RadioButton or
        BuilderFieldType.Choice;

    public static IReadOnlyList<string> ParseTableFields(JsonElement configuration)
    {
        if (!configuration.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Array ||
            fields.GetArrayLength() is < 1 or > 8)
            throw new ArgumentException("Table widgets require one to eight field keys.");
        var result = fields.EnumerateArray().Select(field => field.ValueKind == JsonValueKind.String
            ? field.GetString()?.Trim() : null).ToArray();
        if (result.Any(string.IsNullOrWhiteSpace) || result.Any(field => field!.Length > 160) ||
            result.Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Length)
            throw new ArgumentException("Table widget field keys must be non-empty and unique.");
        return result.Select(field => field!).ToArray();
    }

    public static void ValidateGroupField(string key, IEnumerable<BuilderField> fields)
    {
        var field = fields.SingleOrDefault(candidate => string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase));
        if (field is null || !IsGroupField(field.Type))
            throw new ArgumentException("Chart group fields must be readable text, choice, boolean, or date fields on the selected object.");
    }

    public static IReadOnlyList<DashboardWidgetFilter> Parse(JsonElement configuration)
    {
        if (!configuration.TryGetProperty("filters", out var filters)) return [];
        if (filters.ValueKind != JsonValueKind.Array || filters.GetArrayLength() > 5)
            throw new ArgumentException("Dashboard widgets may contain up to five filters.");

        var result = new List<DashboardWidgetFilter>();
        foreach (var filter in filters.EnumerateArray())
        {
            if (filter.ValueKind != JsonValueKind.Object ||
                !filter.TryGetProperty("field", out var field) || field.ValueKind != JsonValueKind.String ||
                !filter.TryGetProperty("operator", out var op) || op.ValueKind != JsonValueKind.String ||
                !filter.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String)
                throw new ArgumentException("Each dashboard filter needs a field, operator, and string value.");

            var fieldKey = field.GetString()?.Trim();
            var operatorKey = op.GetString()?.Trim().ToLowerInvariant();
            var expected = value.GetString();
            if (string.IsNullOrWhiteSpace(fieldKey) || fieldKey.Length > 160 || string.IsNullOrWhiteSpace(operatorKey) ||
                !Operators.Contains(operatorKey) || expected is null || expected.Length > 500)
                throw new ArgumentException("A dashboard filter contains an unsupported field, operator, or value.");
            result.Add(new DashboardWidgetFilter(fieldKey, operatorKey, expected));
        }
        if (result.Select(filter => filter.Field).Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Count)
            throw new ArgumentException("A dashboard widget cannot filter the same field more than once.");
        return result;
    }

    public static void Validate(IReadOnlyList<DashboardWidgetFilter> filters, IEnumerable<BuilderField> fields)
    {
        foreach (var filter in filters)
        {
            var field = fields.SingleOrDefault(candidate => string.Equals(candidate.Key, filter.Field, StringComparison.OrdinalIgnoreCase));
            if (field is null) throw new ArgumentException($"Dashboard filter field '{filter.Field}' does not exist on the selected data object.");
            if (filter.Operator is "gt" or "gte" or "lt" or "lte")
            {
                if (field.Type is not (BuilderFieldType.Integer or BuilderFieldType.Decimal) ||
                    !decimal.TryParse(filter.Value, System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out _))
                    throw new ArgumentException($"Dashboard filter '{filter.Field}' needs a numeric field and numeric comparison value.");
            }
        }
    }

    public static List<BuilderRecord> Apply(IEnumerable<BuilderRecord> records, IReadOnlyList<DashboardWidgetFilter> filters)
    {
        if (filters.Count == 0) return records.ToList();
        return records.Where(record => Matches(record.DataJson, filters)).ToList();
    }

    private static bool Matches(string dataJson, IReadOnlyList<DashboardWidgetFilter> filters)
    {
        using var data = JsonDocument.Parse(dataJson);
        if (data.RootElement.ValueKind != JsonValueKind.Object) return false;
        foreach (var filter in filters)
        {
            var property = data.RootElement.EnumerateObject().FirstOrDefault(item =>
                string.Equals(item.Name, filter.Field, StringComparison.OrdinalIgnoreCase));
            if (property.Name is null) return false;

            var actual = property.Value;
            var actualText = actual.ValueKind == JsonValueKind.String ? actual.GetString() ?? string.Empty : actual.ToString();
            var equal = string.Equals(actualText, filter.Value, StringComparison.OrdinalIgnoreCase);
            var matches = filter.Operator switch
            {
                "eq" => equal,
                "neq" => !equal,
                "contains" => actualText.Contains(filter.Value, StringComparison.OrdinalIgnoreCase),
                "gt" => CompareNumber(actual, filter.Value, (left, right) => left > right),
                "gte" => CompareNumber(actual, filter.Value, (left, right) => left >= right),
                "lt" => CompareNumber(actual, filter.Value, (left, right) => left < right),
                "lte" => CompareNumber(actual, filter.Value, (left, right) => left <= right),
                _ => false
            };
            if (!matches) return false;
        }
        return true;
    }

    private static bool CompareNumber(JsonElement actual, string expected,
        Func<decimal, decimal, bool> compare) => actual.ValueKind == JsonValueKind.Number &&
        actual.TryGetDecimal(out var left) && decimal.TryParse(expected, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var right) && compare(left, right);
}
