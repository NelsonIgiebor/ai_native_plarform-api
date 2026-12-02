using System.Text.Json;
using System.Text;
using SorteFederation.Execution.Contracts;

namespace SorteFederation.Connectors.Json;

public sealed class JsonDataAdapter : IDataAdapter
{
    public ConnectorManifestV1 Describe() => new("json", "1.0.0", "JSON field mapping", ["map"], false);

    public JsonElement Map(MapRequestV1 request, CancellationToken ct = default)
    {
        if (request.SchemaVersion != 1 || request.Source.ValueKind != JsonValueKind.Object || request.Mappings is null || request.Mappings.Length is < 1 or > 64)
            throw new AdapterValidationException("Provide contract version 1, an object and 1–64 field mappings.");

        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var outputBytes = 2;

        foreach (var mapping in request.Mappings)
        {
            ct.ThrowIfCancellationRequested();
            if (mapping is null || !Identifier(mapping.TargetField) || mapping.SourcePath is null || mapping.SourcePath.Length > 200 ||
                mapping.SourcePath.Split('.').Length > 8 || !mapping.SourcePath.Split('.').All(Identifier) || result.ContainsKey(mapping.TargetField))
                throw new AdapterValidationException("Mappings must use unique field names and valid bounded property paths.");

            var value = request.Source; var found = true;

            foreach (var part in mapping.SourcePath.Split('.'))
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(part, out value))
                {
                    found = false; break;
                }

            if (!found && mapping.Required) throw new AdapterValidationException("A required source field is missing.");
            outputBytes += mapping.TargetField.Length + 4 + (found ? Encoding.UTF8.GetByteCount(value.GetRawText()) : 4);
            if (outputBytes > 65_536) throw new AdapterValidationException("Mapped output exceeds the 64 KiB budget.");
            result[mapping.TargetField] = found ? value.Clone() : JsonSerializer.SerializeToElement<object?>(null);
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(result);

        if (bytes.Length > 65_536) throw new AdapterValidationException("Mapped output exceeds the 64 KiB budget.");

        using var document = JsonDocument.Parse(bytes);

        return document.RootElement.Clone();
    }
    private static bool Identifier(string? value) => value is { Length: > 0 and <= 64 } && char.IsAsciiLetter(value[0]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && value is not ("constructor" or "prototype");
}
