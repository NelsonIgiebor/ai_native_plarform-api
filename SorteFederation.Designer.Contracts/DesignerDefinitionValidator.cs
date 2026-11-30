using System.Text.Json;
using System.Text.RegularExpressions;
using Cronos;
using Json.Schema;


namespace SorteFederation.Designer.Contracts;

public static partial class DesignerDefinitionValidator
{
    private static readonly Dictionary<string, JsonSchema> Schemas = Load();
    public static string? GetSchema(string kind)
    {
        if (!Schemas.ContainsKey(kind)) return null;
        using var stream = typeof(DesignerDefinitionValidator).Assembly.GetManifestResourceStream("sortePlatform.Designer.Contracts.designer.schema.json")!;
        using var reader = new StreamReader(stream);
        var node = System.Text.Json.Nodes.JsonNode.Parse(reader.ReadToEnd())!;
        node["$ref"] = $"#/$defs/{kind}";
        return node.ToJsonString();
    }
    private static Dictionary<string, JsonSchema> Load()
    {
        using var stream = typeof(DesignerDefinitionValidator).Assembly.GetManifestResourceStream("sortePlatform.Designer.Contracts.designer.schema.json")!;
        using var reader = new StreamReader(stream); var text = reader.ReadToEnd();
        return new[] { "process", "schedule", "email" }.ToDictionary(kind => kind, kind =>
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(text)!;
            node["$ref"] = $"#/$defs/{kind}";
            using var root = JsonDocument.Parse(node.ToJsonString());
            return JsonSchema.Build(root.RootElement.Clone(), new BuildOptions { SchemaRegistry = new SchemaRegistry() });
        });
    }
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
    private static bool Bounded(JsonElement value, int depth, ref int count)
    {
        if (depth > 24 || ++count > 10000) return false;
        if (value.ValueKind == JsonValueKind.Object)
        { var names = new HashSet<string>(); foreach (var p in value.EnumerateObject()) if (!names.Add(p.Name) || !Bounded(p.Value, depth + 1, ref count)) return false; }
        if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) if (!Bounded(item, depth + 1, ref count)) return false;
        return true;
    }
    [GeneratedRegex(@"\{\{([A-Za-z][A-Za-z0-9_]{0,63})\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
