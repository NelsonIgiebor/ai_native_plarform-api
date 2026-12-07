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

    public static CanonicalModelDocumentV1 ParseAndValidate(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 1_048_576)
            throw new ArgumentException("Catalog JSON is required and must be at most 1 MiB.", nameof(json));
        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        var document = JsonSerializer.Deserialize<CanonicalModelDocumentV1>(parsed.RootElement.GetRawText(),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true })
            ?? throw new ArgumentException("Catalog JSON is empty.", nameof(json));
        var errors = Validate(document);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(json));
        return document;
    }

    public static IReadOnlyList<string> Validate(CanonicalModelDocumentV1? document)
    {
        var errors = new List<string>();
        if (document is null) return ["Catalog document is required."];
        if (document.Version < 1) errors.Add("Catalog version must be positive.");
        if (document.Entities is null || document.Entities.Count is < 1 or > 100)
            errors.Add("Catalog must contain between 1 and 100 entities.");
        if (document.Entities is null) return errors;
        if (document.Entities.Select(x => x?.Key).Where(x => x is not null).Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.Entities.Count)
            errors.Add("Entity keys must be unique.");
        foreach (var entity in document.Entities)
        {
            if (entity is null) { errors.Add("Entity entries cannot be empty."); continue; }
            if (!ValidKey(entity.Key) || string.IsNullOrWhiteSpace(entity.Name) || entity.Name.Length > 120 ||
                entity.Description is null || entity.Description.Length > 1000)
                errors.Add("Each entity needs a valid key, a name of at most 120 characters, and a description of at most 1,000 characters.");
            if (entity.Fields is null || entity.Fields.Count is < 1 or > 250)
            { errors.Add($"Entity '{entity.Key}' must contain between 1 and 250 fields."); continue; }
            if (entity.Fields.Select(x => x?.Key).Where(x => x is not null).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entity.Fields.Count)
                errors.Add($"Field keys in entity '{entity.Key}' must be unique.");
            foreach (var field in entity.Fields)
            {
                if (field is null) { errors.Add($"Entity '{entity.Key}' contains an empty field."); continue; }
                if (!ValidKey(field.Key) || string.IsNullOrWhiteSpace(field.Name) || field.Name.Length > 120 ||
                    field.Description is null || field.Description.Length > 1000 ||
                    field.DataType is not ("string" or "number" or "integer" or "boolean" or "date"))
                    errors.Add($"Fields in entity '{entity.Key}' need a valid key, name, description, and supported data type.");
                if (field.ProviderFieldHints?.Count > 64 || field.ProviderFieldHints?.Any(pair =>
                        string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 80 || string.IsNullOrWhiteSpace(pair.Value) || pair.Value.Length > 200) == true)
                    errors.Add($"Provider hints for '{entity.Key}.{field.Key}' must contain at most 64 key/value pairs of at most 80/200 characters.");
            }
        }
        return errors;
    }

    private static bool ValidKey(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 80 &&
        char.IsAsciiLetterLower(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c));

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
        if (Validate(document).Count > 0)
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
        => Preview(CanonicalModelCatalogV1.Entities, CanonicalModelCatalogV1.Version, entityKey, source, mappings);

    public static CanonicalMappingPreviewV1 Preview(CanonicalModelDocumentV1 catalog, string entityKey, JsonElement source,
        IReadOnlyCollection<CanonicalFieldMapV1> mappings)
        => Preview(catalog.Entities, catalog.Version, entityKey, source, mappings);

    private static CanonicalMappingPreviewV1 Preview(IReadOnlyList<CanonicalEntityV1> entities, int modelVersion,
        string entityKey, JsonElement source, IReadOnlyCollection<CanonicalFieldMapV1> mappings)
    {
        var entity = entities.FirstOrDefault(x => string.Equals(x.Key, entityKey, StringComparison.OrdinalIgnoreCase))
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

            var field = entity.Fields.FirstOrDefault(x => string.Equals(x.Key, mapping.CanonicalFieldKey, StringComparison.OrdinalIgnoreCase));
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

        return new CanonicalMappingPreviewV1(entity.Key, modelVersion,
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
