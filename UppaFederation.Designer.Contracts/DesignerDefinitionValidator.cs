using System.Text.Json;
using System.Text.RegularExpressions;
using Cronos;
using Json.Schema;


namespace UppaFederation.Designer.Contracts;

/// <summary>
/// Provides schema retrieval, cron normalization, and validation for designer definitions.
/// </summary>
public static partial class DesignerDefinitionValidator
{
    private static readonly Dictionary<string, JsonSchema> Schemas = Load();

    /// <summary>
    /// Gets the JSON schema for the specified kind.
    /// </summary>
    /// <param name="kind">The kind of schema to retrieve.</param>
    /// <returns>The JSON schema for the specified kind; otherwise, null if the kind is not defined.</returns>
    public static string? GetSchema(string kind)
    {
        if (!Schemas.ContainsKey(kind)) return null;
        using var stream = typeof(DesignerDefinitionValidator).Assembly.GetManifestResourceStream("uppaFederation.Designer.Contracts.designer.schema.json")!;
        using var reader = new StreamReader(stream);
        var node = System.Text.Json.Nodes.JsonNode.Parse(reader.ReadToEnd())!;
        node["$ref"] = $"#/$defs/{kind}";
        return node.ToJsonString();
    }

    /// <summary>
    /// Loads the process, schedule, and email JSON schemas.
    /// </summary>
    /// <remarks>Loads the designer schema from the assembly manifest resource and builds a schema for each
    /// supported kind.</remarks>
    /// <returns>A dictionary containing the named JSON schemas.</returns>
    private static Dictionary<string, JsonSchema> Load()
    {
        using var stream = typeof(DesignerDefinitionValidator).Assembly.GetManifestResourceStream("uppaFederation.Designer.Contracts.designer.schema.json")!;
        using var reader = new StreamReader(stream); var text = reader.ReadToEnd();
        return new[] { "process", "schedule", "email" }.ToDictionary(kind => kind, kind =>
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
            node["$ref"] = $"#/$defs/{kind}";
            using var root = JsonDocument.Parse(node.ToJsonString());
            return JsonSchema.Build(root.RootElement.Clone(), new BuildOptions { SchemaRegistry = new SchemaRegistry() });
        });
    }

    /// <summary>
    /// Validates a designer definition against the registered document kind schema and kind-specific rules.
    /// </summary>
    /// <remarks>Returns one of the unsupported-kind, size-or-duplicate-property, or schema-validation errors
    /// before evaluating kind-specific rules.</remarks>
    /// <param name="kind">The document kind.</param>
    /// <param name="value">The JSON document to validate.</param>
    /// <returns>Validation error messages, or an empty array when the definition is valid.</returns>
    public static string[] Validate(string kind, JsonElement value)
    {
        if (!Schemas.TryGetValue(kind, out var schema)) return ["Unsupported document kind."];
        var count = 0;
        if (!Bounded(value, 0, ref count)) return ["Definition exceeds size limits or has duplicate JSON properties."];
        if (!schema.Evaluate(value).IsValid) return ["Definition does not match the version 1 designer schema."];
        var errors = new List<string>();
        if (kind == "schedule")
        {
            try { NormalizeCron(value.GetProperty("cron").GetString()!); } catch (ArgumentException e) { errors.Add(e.Message); }
            var zone = value.GetProperty("timeZone").GetString()!;
            if (zone != "UTC" && !TimeZoneInfo.TryConvertIanaIdToWindowsId(zone, out _)) errors.Add("Use an IANA time zone or UTC.");
            try { TimeZoneInfo.FindSystemTimeZoneById(zone); } catch (TimeZoneNotFoundException) { errors.Add("Unknown time zone."); } catch (InvalidTimeZoneException) { errors.Add("Invalid time zone."); }
        }
        if (kind == "email") ValidateEmail(value, errors);
        if (kind == "process") ValidateProcess(value, errors);
        return errors.Take(100).ToArray();
    }

    /// <summary>
    /// Normalizes a cron expression to five-field minute precision.
    /// </summary>
    /// <param name="expression">The cron expression to normalize.</param>
    /// <returns>The normalized five-field cron expression.</returns>
    /// <exception cref="ArgumentException">A six-field expression has nonzero seconds, or the expression is not a valid five-field cron expression.</exception>

    public static string NormalizeCron(string expression)
    {
        var fields = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 6)
        {
            if (fields[0] != "0") throw new ArgumentException("Schedules support minute precision; seconds must be zero.");
            fields = fields[1..];
        }
        var normalized = string.Join(' ', fields);
        if (fields.Length != 5 || !CronExpression.TryParse(normalized, out _)) throw new ArgumentException("Invalid five-field cron expression.");
        return normalized;
    }

    /// <summary>
    /// Validates the structure and content of an email template.
    /// </summary>
    /// <param name="value">The JSON element containing the email template definition.</param>
    /// <param name="errors">The list that receives validation error messages.</param>
    private static void ValidateEmail(JsonElement value, List<string> errors)
    {
        var variables = value.GetProperty("variables").EnumerateArray().Select(x => x.GetString()!).ToHashSet();

        var texts = new List<string> { value.GetProperty("subject").GetString()!, value.GetProperty("plainText").GetString()! };

        if (value.TryGetProperty("previewText", out var preview)) texts.Add(preview.GetString()!);

        if (texts[0].IndexOfAny(['\r', '\n']) >= 0) errors.Add("Subject cannot contain newlines.");

        foreach (var block in value.GetProperty("blocks").EnumerateArray())
        {
            var type = block.GetProperty("type").GetString();
            if (type != "divider" && (!block.TryGetProperty("text", out var text) || string.IsNullOrWhiteSpace(text.GetString()))) errors.Add("Text blocks require text.");
            if (block.TryGetProperty("text", out var content)) texts.Add(content.GetString()!);
            if (type == "button")
            {
                if (!block.TryGetProperty("url", out var url)) { errors.Add("Buttons require a URL."); continue; }
                var raw = url.GetString()!; texts.Add(raw);
                var substituted = Placeholder().Replace(raw, "value");
                if (!Uri.TryCreate(substituted, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)) errors.Add("Buttons require an absolute HTTPS URL.");
            }
            else if (block.TryGetProperty("url", out _)) errors.Add("Only buttons can specify a URL.");
        }
        foreach (var text in texts)
        {
            foreach (Match match in Placeholder().Matches(text)) if (!variables.Contains(match.Groups[1].Value)) errors.Add("Template uses an undeclared variable.");
            var remainder = Placeholder().Replace(text, "");
            if (remainder.Contains("{{") || remainder.Contains("}}")) errors.Add("Invalid variable placeholder. Use {{variableName}}.");
        }
    }

    /// <summary>
    /// Validates the process structure and records validation errors.
    /// </summary>
    /// <param name="value">The process JSON to validate.</param>
    /// <param name="errors">The collection that receives validation errors.</param>
    private static void ValidateProcess(JsonElement value, List<string> errors)
    {
        var nodes = value.GetProperty("nodes").EnumerateArray().ToArray();
        var ids = nodes.Select(x => x.GetProperty("id").GetString()!).ToHashSet();

        if (ids.Count != nodes.Length) errors.Add("Node IDs must be unique.");

        var starts = nodes.Where(x => x.GetProperty("kind").GetString() == "start").ToArray();

        if (starts.Length != 1 || !nodes.Any(x => x.GetProperty("kind").GetString() == "end")) errors.Add("A process requires exactly one start and at least one end.");

        var connections = value.GetProperty("connections").EnumerateArray().ToArray();
        var edges = new HashSet<string>();

        foreach (var edge in connections)
        {
            var from = edge.GetProperty("from").GetString()!; var to = edge.GetProperty("to").GetString()!;
            if (!ids.Contains(from) || !ids.Contains(to)) errors.Add("Connection references an unknown node.");
            if (from == to) errors.Add("Self connections are unsupported.");
            if (!edges.Add(from + ":" + edge.GetProperty("outcome").GetString())) errors.Add("Each node outcome can have only one connection.");
        }

        foreach (var node in nodes)
        {
            var kind = node.GetProperty("kind").GetString(); var id = node.GetProperty("id").GetString();

            var outcomes = connections.Where(x => x.GetProperty("from").GetString() == id).Select(x => x.GetProperty("outcome").GetString()).ToHashSet();

            var required = kind switch { "end" => Array.Empty<string>(), "approval" => new[] { "approved", "rejected" }, "condition" => new[] { "true", "false" }, _ => new[] { "next" } };

            if (!outcomes.SetEquals(required)) errors.Add("Node connections do not match its supported outcomes.");

            if (kind == "start" && connections.Any(x => x.GetProperty("to").GetString() == id)) errors.Add("Start cannot have incoming connections.");


            foreach (var (property, allowed) in new[] { ("approvers", kind == "approval"), ("condition", kind == "condition"), ("task", kind == "action") })
                if (node.TryGetProperty(property, out _) != allowed) errors.Add($"Node {kind} has missing or unsupported {property}.");

            if (node.TryGetProperty("approvers", out var approvers) && approvers.EnumerateArray().Any(x => !Guid.TryParse(x.GetProperty("id").GetString(), out var guid) || guid == Guid.Empty)) errors.Add("Approver IDs must be nonempty UUIDs.");
        }

        if (starts.Length == 1)
        {
            var reached = new HashSet<string>(); var pending = new Stack<string>(); pending.Push(starts[0].GetProperty("id").GetString()!);
            while (pending.TryPop(out var id)) if (reached.Add(id)) foreach (var edge in connections.Where(x => x.GetProperty("from").GetString() == id)) pending.Push(edge.GetProperty("to").GetString()!);
            if (!reached.SetEquals(ids)) errors.Add("All nodes must be reachable from start.");
        }
    }

    /// <summary>
    /// Determines whether a JSON value satisfies nesting, element, and duplicate-property limits.
    /// </summary>
    /// <remarks>Nesting is limited to 24 levels and traversal is limited to 10,000 visited values.</remarks>
    /// <param name="value">The JSON value to validate.</param>
    /// <param name="depth">The current nesting depth.</param>
    /// <param name="count">The cumulative number of JSON values visited. Incremented by this method and recursively validated.</param>
    /// <returns><see langword="true"/> when the JSON value remains within the supported limits and contains no duplicate object
    /// property names; otherwise, <see langword="false"/>.</returns>
    private static bool Bounded(JsonElement value, int depth, ref int count)
    {
        if (depth > 24 || ++count > 10000) return false;

        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>();
            foreach (var p in value.EnumerateObject()) if (!names.Add(p.Name) || !Bounded(p.Value, depth + 1, ref count))
                return false;
        }

        if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) if (!Bounded(item, depth + 1, ref count)) return false;
        return true;
    }
    [GeneratedRegex(@"\{\{([A-Za-z][A-Za-z0-9_]{0,63})\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
