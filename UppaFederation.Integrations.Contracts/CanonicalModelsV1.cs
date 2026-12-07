using System.Text.Json;
using System.Text.Json.Nodes;

namespace UppaFederation.Integrations.Contracts;
 
public static class CanonicalModelCatalogV1
{
    private static readonly CanonicalModelDocumentV1 Catalog = Load();

    public static int Version => Catalog.Version;
    public static IReadOnlyList<CanonicalEntityV1> Entities => Catalog.Entities;

    public static CanonicalEntityV1? FindEntity(string? key) =>
        Entities.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));

    public static CanonicalFieldV1? FindField(string? entityKey, string? fieldKey) =>
        FindEntity(entityKey)?.Fields.FirstOrDefault(x => string.Equals(x.Key, fieldKey, StringComparison.OrdinalIgnoreCase));

    private static CanonicalModelDocumentV1 Load()
    {
        var assembly = typeof(CanonicalModelCatalogV1).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .SingleOrDefault(name => name.EndsWith("canonical-models.v1.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The canonical ERP model catalog resource is missing.");
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The canonical ERP model catalog resource cannot be opened.");
        var document = JsonSerializer.Deserialize<CanonicalModelDocumentV1>(stream,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("The canonical ERP model catalog is empty.");
        if (document.Version < 1 || document.Entities.Count == 0 ||
            document.Entities.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.Entities.Count ||
            document.Entities.Any(entity => string.IsNullOrWhiteSpace(entity.Key) || entity.Fields.Count == 0 ||
                entity.Fields.Select(field => field.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entity.Fields.Count ||
                entity.Fields.Any(field => string.IsNullOrWhiteSpace(field.Key) || field.DataType is not ("string" or "number" or "integer" or "boolean" or "date"))))
            throw new InvalidOperationException("The canonical ERP model catalog has invalid or duplicate entity/field definitions.");
        return document;
    }
}

public sealed record CanonicalModelDocumentV1(int Version, IReadOnlyList<CanonicalEntityV1> Entities);
public sealed record CanonicalEntityV1(string Key, string Name, string Description, IReadOnlyList<CanonicalFieldV1> Fields);
public sealed record CanonicalFieldV1(string Key, string Name, string DataType, bool Required, string Description,
    IReadOnlyDictionary<string, string>? ProviderFieldHints = null);
public sealed record CanonicalFieldMapV1(string SourcePath, string CanonicalFieldKey, string? TransformationJson = null);
public sealed record CanonicalMapRequestV1(string EntityKey, JsonElement Source, CanonicalFieldMapV1[] Mappings);
public sealed record CanonicalMappingPreviewV1(string EntityKey, int ModelVersion, JsonElement Data, bool Valid, IReadOnlyList<string> Errors);

public static class CanonicalRecordMapperV1
{
    public static CanonicalMappingPreviewV1 Preview(string entityKey, JsonElement source,
        IReadOnlyCollection<CanonicalFieldMapV1> mappings)
    {
        var entity = CanonicalModelCatalogV1.FindEntity(entityKey)
            ?? throw new ArgumentException("Canonical entity is not supported.", nameof(entityKey));
        if (source.ValueKind != JsonValueKind.Object || mappings.Count > 64)
            throw new ArgumentException("Source must be a JSON object with no more than 64 field mappings.");

        var output = new JsonObject();
        var errors = new List<string>();
        var mappedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.SourcePath) || mapping.SourcePath.Length > 200 ||
                mapping.SourcePath.Split('.').Length > 8 ||
                mapping.SourcePath.Split('.').Any(part => part.Length is 0 or > 64 || !char.IsAsciiLetter(part[0]) ||
                    !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
            {
                errors.Add("A source field path is invalid.");
                continue;
            }

            var field = CanonicalModelCatalogV1.FindField(entity.Key, mapping.CanonicalFieldKey);
            if (field is null) { errors.Add($"Canonical field '{mapping.CanonicalFieldKey}' is not supported."); continue; }
            if (!mappedKeys.Add(field.Key)) { errors.Add($"Canonical field '{field.Name}' is mapped more than once."); continue; }

            if (!TryReadSourceValue(source, mapping.SourcePath, out var sourceValue))
            {
                if (field.Required) errors.Add($"Required field '{field.Name}' could not be read from '{mapping.SourcePath}'.");
                continue;
            }
            if (field.Required && (sourceValue.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
                sourceValue.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(sourceValue.GetString())))
            {
                errors.Add($"Required field '{field.Name}' has an empty value.");
                continue;
            }

            try
            {
                output[field.Key] = ConvertValue(ApplyValueMap(sourceValue, mapping.TransformationJson), field);
            }
            catch (FormatException) { errors.Add($"Value from '{mapping.SourcePath}' cannot be converted to {field.DataType} for '{field.Name}'."); }
            catch (JsonException) { errors.Add($"Transformation for '{field.Name}' is invalid."); }
        }

        foreach (var required in entity.Fields.Where(x => x.Required))
            if (!mappedKeys.Contains(required.Key)) errors.Add($"Required canonical field '{required.Name}' has no mapping.");

        return new CanonicalMappingPreviewV1(entity.Key, CanonicalModelCatalogV1.Version,
            JsonSerializer.SerializeToElement(output), errors.Count == 0, errors);
    }

    private static bool TryReadSourceValue(JsonElement source, string path, out JsonElement value)
    {
        if (TryGetProperty(source, path, out value)) return true;
        var current = source;
        foreach (var segment in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !TryGetProperty(current, segment, out current))
            {
                value = default;
                return false;
            }
        }
        value = current;
        return true;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        value = default;
        return false;
    }

    private static JsonElement ApplyValueMap(JsonElement source, string? transformationJson)
    {
        if (string.IsNullOrWhiteSpace(transformationJson) || source.ValueKind == JsonValueKind.Null) return source;
        using var transformation = JsonDocument.Parse(transformationJson);
        if (transformation.RootElement.ValueKind != JsonValueKind.Object ||
            transformation.RootElement.EnumerateObject().Any(x => !x.NameEquals("valueMap")) ||
            !transformation.RootElement.TryGetProperty("valueMap", out var valueMap)) return source;
        if (valueMap.ValueKind != JsonValueKind.Object) throw new JsonException();
        var key = source.ValueKind == JsonValueKind.String ? source.GetString() ?? string.Empty : source.ToString();
        foreach (var pair in valueMap.EnumerateObject())
            if (string.Equals(pair.Name, key, StringComparison.OrdinalIgnoreCase)) return pair.Value;
        return source;
    }

    private static JsonNode? ConvertValue(JsonElement source, CanonicalFieldV1 field)
    {
        if (source.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (source.ValueKind is JsonValueKind.Object or JsonValueKind.Array) throw new FormatException();
        var text = source.ValueKind == JsonValueKind.String ? source.GetString() ?? string.Empty : source.ToString();
        return field.DataType switch
        {
            "string" => JsonValue.Create(text),
            "number" when source.ValueKind == JsonValueKind.Number && source.TryGetDecimal(out var numericValue) => JsonValue.Create(numericValue),
            "number" when decimal.TryParse(text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsedNumber) => JsonValue.Create(parsedNumber),
            "integer" when source.ValueKind == JsonValueKind.Number && source.TryGetInt64(out var integerValue) => JsonValue.Create(integerValue),
            "integer" when long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsedInteger) => JsonValue.Create(parsedInteger),
            "boolean" when source.ValueKind is JsonValueKind.True or JsonValueKind.False => JsonValue.Create(source.GetBoolean()),
            "boolean" when text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1" => JsonValue.Create(true),
            "boolean" when text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "0" => JsonValue.Create(false),
            "date" when DateOnly.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) => JsonValue.Create(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            _ => throw new FormatException()
        };
    }
}
