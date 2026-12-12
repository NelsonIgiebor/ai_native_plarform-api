using System.Text.Json;
using System.Text.Json.Nodes;

namespace UppaFederation.Integrations.Contracts;

/// <summary>
/// Provides access to and validation of the version 1 canonical ERP model catalog.
/// </summary>
public static class CanonicalModelCatalogV1
{
    private static readonly CanonicalModelDocumentV1 Catalog = Load();

    public static int Version => Catalog.Version;
    public static IReadOnlyList<CanonicalEntityV1> Entities => Catalog.Entities;

    public static CanonicalEntityV1? FindEntity(string? key) =>
        Entities.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));

    public static CanonicalFieldV1? FindField(string? entityKey, string? fieldKey) =>
        FindEntity(entityKey)?.Fields.FirstOrDefault(x => string.Equals(x.Key, fieldKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Parses catalog JSON and validates it as a canonical model document.
    /// </summary>
    /// <param name="json">The catalog JSON to parse and validate.</param>
    /// <returns>The parsed and validated canonical model document.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="json" /> is empty, exceeds 1 MiB, cannot produce a canonical model document, or
    /// fails validation.</exception>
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

    /// <summary>
    /// Validates a canonical catalog document and returns all validation errors.
    /// </summary>
    /// <remarks>Validation checks the catalog version and entity and field counts and keys, required names
    /// and descriptions, supported field data types, and provider field hints.</remarks>
    /// <param name="document">The catalog document to validate.</param>
    /// <returns>A read-only list containing each validation error found.</returns>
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

    /// <summary>
    /// Validates that a key starts with a lowercase ASCII letter and contains only ASCII letters or digits.
    /// </summary>
    /// <remarks>The key is nonempty, contains no more than 80 characters, starts with a lowercase ASCII
    /// letter, and contains only ASCII letters or digits.</remarks>
    /// <param name="value">The key to validate.</param>
    /// <returns><see langword="true"/> if the key is valid; otherwise, <see langword="false"/>.</returns>
    private static bool ValidKey(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 80 &&
        char.IsAsciiLetterLower(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c));

    /// <summary>
    /// Loads and validates the canonical ERP model catalog.
    /// </summary>
    /// <returns>The deserialized canonical ERP model catalog.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the catalog resource is missing or cannot be opened, is empty, or contains invalid or duplicate
    /// entity or field definitions.</exception>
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

/// <summary>
/// Represents version 1 of a canonical model document.
/// </summary>
/// <param name="Version">The canonical model document format version.</param>
/// <param name="Entities">The entities contained in the document.</param>
public sealed record CanonicalModelDocumentV1(int Version, IReadOnlyList<CanonicalEntityV1> Entities);

/// <summary>
/// Represents a canonical entity definition.
/// </summary>
/// <param name="Key">The unique key that identifies the entity.</param>
/// <param name="Name">The display name of the entity.</param>
/// <param name="Description">A description of the entity.</param>
/// <param name="Fields">The fields that belong to the entity.</param>
public sealed record CanonicalEntityV1(string Key, string Name, string Description, IReadOnlyList<CanonicalFieldV1> Fields);

/// <summary>
/// Defines a canonical field used to map and describe provider-specific field data.
/// </summary>
/// <param name="Key">The unique canonical key for the field.</param>
/// <param name="Name">The display name of the field.</param>
/// <param name="DataType">The canonical data type of the field.</param>
/// <param name="Required">Whether the field is required.</param>
/// <param name="Description">The description of the field.</param>
/// <param name="ProviderFieldHints">Optional mappings of provider field names or identifiers to canonical field values.</param>
public sealed record CanonicalFieldV1(string Key, string Name, string DataType, bool Required, string Description,
    IReadOnlyDictionary<string, string>? ProviderFieldHints = null);

/// <summary>
/// Maps a source field path to a canonical field key.
/// </summary>
/// <param name="SourcePath">The path to the source field.</param>
/// <param name="CanonicalFieldKey">The canonical field key assigned to the source field.</param>
/// <param name="TransformationJson">Optional JSON describing transformations applied to the source value.</param>
public sealed record CanonicalFieldMapV1(string SourcePath, string CanonicalFieldKey, string? TransformationJson = null);

/// <summary>
/// Represents a request to map source JSON data to canonical fields.
/// </summary>
/// <param name="EntityKey">The key that identifies the target canonical entity.</param>
/// <param name="Source">The source JSON data to map.</param>
/// <param name="Mappings">The canonical field mappings to apply to the source data.</param>
public sealed record CanonicalMapRequestV1(string EntityKey, JsonElement Source, CanonicalFieldMapV1[] Mappings);

/// <summary>
/// Represents a preview of canonical mapping data for an entity.
/// </summary>
/// <param name="EntityKey">The key identifying the entity.</param>
/// <param name="ModelVersion">The version of the canonical model.</param>
/// <param name="Data">The canonical mapping preview data.</param>
/// <param name="Valid">Whether the canonical mapping is valid.</param>
/// <param name="Errors">The validation errors produced by the mapping preview.</param>
public sealed record CanonicalMappingPreviewV1(string EntityKey, int ModelVersion, JsonElement Data, bool Valid, IReadOnlyList<string> Errors);

/// <summary>
/// Maps JSON source fields to canonical fields for the version 1 canonical model.
/// </summary>
/// <remarks>Validates the entity, source JSON, field mappings, required fields, value transformations, and
/// canonical field types.</remarks>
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

    /// <summary>
    /// Attempts to read a JSON property by an exact or dot-separated path.
    /// </summary>
    /// <remarks>The exact path is checked before navigating through nested JSON objects.</remarks>
    /// <param name="source">The JSON element to search.</param>
    /// <param name="path">The property name or dot-separated property path.</param>
    /// <param name="value">When successful, the value found at the specified path; otherwise, the default JSON element.</param>
    /// <returns><see langword="true"/> if the property is found; otherwise, <see langword="false"/>.</returns>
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

    /// <summary>
    /// Attempts to find a JSON property by name, ignoring case.
    /// </summary>
    /// <remarks>Property names are compared using ordinal, case-insensitive matching.</remarks>
    /// <param name="element">The JSON element whose properties are searched.</param>
    /// <param name="name">The property name to locate.</param>
    /// <param name="value">When found, the property's value; otherwise the default value.</param>
    /// <returns><see langword="true"/> when the property is found; otherwise, <see langword="false"/>.</returns>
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

    /// <summary>
    /// Applies a value map transformation to a JSON value.
    /// </summary>
    /// <remarks>Value-map keys are matched using ordinal, case-insensitive comparison.</remarks>
    /// <param name="source">The JSON value to transform.</param>
    /// <param name="transformationJson">The JSON object containing the value map transformation.</param>
    /// <returns>The mapped JSON value when a matching key exists; otherwise, the source value.</returns>
    /// <exception cref="JsonException">The valueMap property is not a JSON object.</exception>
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

    /// <summary>
    /// Converts a JSON value to the canonical data type defined by the field.
    /// </summary>
    /// <param name="source">The JSON value to convert.</param>
    /// <param name="field">The canonical field that defines the target data type.</param>
    /// <returns>A JSON value representing the converted value, or <see langword="null" /> for a JSON null or undefined value.</returns>
    /// <exception cref="FormatException">Thrown when the source is a JSON object or array, or when it cannot be converted to the field's data type.</exception>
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
