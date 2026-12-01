using System.Globalization;
using System.Text.Json;
using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Services;

/// <summary>Deterministic interpreter for the workflow graph persisted by the Foblex designer.</summary>
public sealed class WorkflowGraphInterpreter
{
    private const int MaxConnectorPayloadBytes = 1_048_576;

    public enum ParallelApprovalAction { AwaitingOthers, AdvanceApproved, AdvanceRejected, AdvanceReturned }
    public sealed record SimulationStep(string NodeId, string Title, string Type, string? Result = null);
    public sealed record SimulationResult(string Status, IReadOnlyList<SimulationStep> Steps, string? AwaitingNodeId = null, string? Message = null, string? Outcome = null, IReadOnlyList<string>? ExpectedDecisionKeys = null);
    public sealed record PlannedAction(string NodeId, string NodeType, string Title, string PayloadJson, DateTimeOffset? RetryAt = null, string? ExecutionContextJson = null);
    public sealed record GraphExecutionResult(bool ReachedEnd, IReadOnlyList<BuilderWorkflowTask> Tasks, IReadOnlyList<PlannedAction> Actions, string? Outcome = null, string ExecutionStateJson = "{}", bool WaitingAtJoin = false);
    private sealed record TokenFrame(string ForkId, string BranchId);
    private sealed record TokenContext(List<TokenFrame> Forks);
    private sealed record ExecutionToken(string NodeId, TokenContext Context);
    private sealed record ConnectorResponseMapping(string Path, string Key);
    public sealed record StepOutputReference(string NodeId, string NodeTitle, string Key);
    private sealed class ExecutionState
    {
        public ExecutionState() { }
        public Dictionary<string, HashSet<string>> JoinArrivals { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> MappedOutputs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }
    private sealed class BoundedMemoryStream(long maximumLength, string nodeTitle) : MemoryStream
    {
        private void EnsureCapacityFor(int count)
        {
            if (count < 0 || Length + count > maximumLength)
                throw new ArgumentException($"Integration node '{nodeTitle}' request body exceeds 1 MB.");
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureCapacityFor(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureCapacityFor(buffer.Length);
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            EnsureCapacityFor(1);
            base.WriteByte(value);
        }
    }
    private readonly Dictionary<string, Node> _nodes;
    private readonly List<Edge> _edges;

    private WorkflowGraphInterpreter(Dictionary<string, Node> nodes, List<Edge> edges)
    {
        _nodes = nodes;
        _edges = edges;
    }

    public IEnumerable<string> StaticApplicationAssignees()
    {
        foreach (var approval in _nodes.Values.Where(node => node.Type == "approval"))
        foreach (var level in ApprovalLevels(approval))
        foreach (var assignee in (level.AssignedTo ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (!TryGetDynamicAssigneeField(assignee, out _)) yield return assignee;

        foreach (var approval in _nodes.Values.Where(node => node.Type == "approval"))
        foreach (var level in ApprovalLevels(approval))
        foreach (var assignee in (level.EscalateTo ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (!TryGetDynamicAssigneeField(assignee, out _)) yield return assignee;

        foreach (var alert in _nodes.Values.Where(node => node.Type == "alert"))
        {
            var recipient = alert.Settings.GetValueOrDefault("recipient");
            if (!string.IsNullOrWhiteSpace(recipient) && !recipient.Contains("{{", StringComparison.Ordinal) &&
                !recipient.Contains("}}", StringComparison.Ordinal))
                yield return recipient.Trim();
        }
    }

    public IEnumerable<(string NodeTitle, string FieldKey)> DynamicApprovalAssigneeFieldReferences()
    {
        foreach (var node in _nodes.Values.Where(item => item.Type == "approval"))
        foreach (var level in ApprovalLevels(node))
        foreach (var value in new[] { level.AssignedTo, level.EscalateTo })
        foreach (var assignee in (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (TryGetDynamicAssigneeField(assignee, out var fieldKey))
                yield return (node.Title, fieldKey);
    }

    public static bool IsDynamicAssigneeReference(string? value) =>
        value is not null && TryGetDynamicAssigneeField(value, out _);

    private static bool TryGetDynamicAssigneeField(string value, out string fieldKey)
    {
        var match = System.Text.RegularExpressions.Regex.Match(value,
            @"\A\{\{\s*([a-zA-Z][a-zA-Z0-9_-]{0,199})\s*\}\}\z");
        fieldKey = match.Success ? match.Groups[1].Value : string.Empty;
        return match.Success;
    }

    private static void ValidateAssigneeExpressions(Node node, IReadOnlyList<ApprovalLevel> levels)
    {
        foreach (var value in levels.SelectMany(level => new[] { level.AssignedTo, level.EscalateTo }))
        foreach (var assignee in (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if ((assignee.Contains("{{", StringComparison.Ordinal) || assignee.Contains("}}", StringComparison.Ordinal)) &&
                !TryGetDynamicAssigneeField(assignee, out _))
                throw new ArgumentException("Approval node '" + node.Title + "' has an invalid dynamic assignee. Use {{FieldKey}} syntax.");
    }

    public Guid? TriggerObjectId
    {
        get
        {
            var trigger = _nodes.Values.SingleOrDefault(node => node.Type == "trigger");
            return trigger is not null && Guid.TryParse(trigger.Settings.GetValueOrDefault("objectId"), out var objectId)
                ? objectId
                : null;
        }
    }

    public bool IsApprovalNode(string nodeId) => _nodes.TryGetValue(nodeId, out var node) && node.Type == "approval";
    public bool HasDataUpdateNodes => _nodes.Values.Any(node => node.Type == "data-update");

    public bool HasApprovalOutcome(string nodeId, string outcome) =>
        IsApprovalNode(nodeId) && _nodes.TryGetValue(nodeId, out var node) &&
        Outgoing(node, outcome).Count > 0;

    public IReadOnlyList<string> ApprovalSimulationDecisionKeys(string? recordJson = null)
    {
        using var record = JsonDocument.Parse(string.IsNullOrWhiteSpace(recordJson) ? "{}" : recordJson);
        var keys = new List<string>();
        foreach (var node in _nodes.Values.Where(node => node.Type == "approval"))
        foreach (var (level, levelIndex) in ApprovalLevels(node).Select((value, index) => (value, index)))
        foreach (var assignee in string.IsNullOrWhiteSpace(recordJson) && level.AssignedTo!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(value => TryGetDynamicAssigneeField(value, out _))
                     ? level.AssignedTo.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                     : ResolveAssignees(level.AssignedTo!, record.RootElement, node.Title))
            keys.Add($"{node.Id}|{levelIndex}|{assignee}");
        return keys;
    }

    private static IReadOnlyList<string> ResolveAssignees(string configured, JsonElement data, string nodeTitle)
    {
        var resolved = new List<string>();
        foreach (var value in configured.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryGetDynamicAssigneeField(value, out var fieldKey))
            {
                resolved.Add(value);
                continue;
            }
            if (!TryGetPropertyIgnoreCase(data, fieldKey, out var fieldValue))
                throw new InvalidOperationException($"Approval node '{nodeTitle}' cannot resolve assignee field '{fieldKey}' from the trigger record.");

            var beforeField = resolved.Count;
            IEnumerable<JsonElement> candidates = fieldValue.ValueKind == JsonValueKind.Array
                ? fieldValue.EnumerateArray().ToArray()
                : [fieldValue];
            foreach (var candidate in candidates)
            {
                if (candidate.ValueKind != JsonValueKind.String || !Guid.TryParse(candidate.GetString(), out var userId) || userId == Guid.Empty)
                    throw new InvalidOperationException($"Approval node '{nodeTitle}' requires '{fieldKey}' to contain one or more valid application user IDs.");
                resolved.Add(userId.ToString("D"));
            }
            if (resolved.Count == beforeField)
                throw new InvalidOperationException($"Approval node '{nodeTitle}' resolved no users from field '{fieldKey}'.");
        }
        if (resolved.Count is < 1 or > 20 || resolved.Distinct(StringComparer.OrdinalIgnoreCase).Count() != resolved.Count)
            throw new InvalidOperationException($"Approval node '{nodeTitle}' must resolve to 1–20 distinct users or roles.");
        return resolved;
    }

    private static string ResolveSingleAssignee(string configured, JsonElement data, string nodeTitle, string settingName)
    {
        var assignees = ResolveAssignees(configured, data, nodeTitle);
        if (assignees.Count != 1)
            throw new InvalidOperationException($"Approval node '{nodeTitle}' must resolve exactly one user or role for '{settingName}'.");
        return assignees[0];
    }

    public bool IsManualStart
    {
        get
        {
            var trigger = _nodes.Values.Single(node => node.Type == "trigger");
            return string.Equals(trigger.Settings.GetValueOrDefault("event") ?? "record-created", "manual",
                StringComparison.Ordinal);
        }
    }

    public IEnumerable<(string NodeTitle, string FieldKey)> ActionTemplateFieldReferences()
    {
        foreach (var node in _nodes.Values.Where(node => node.Type is "email" or "alert" or "connector"))
        {
            var settingNames = node.Type switch
            {
                "email" => new[] { "recipient", "subject", "body" },
                "alert" => new[] { "recipient", "message" },
                _ => new[] { "payloadTemplate" }
            };
            foreach (var settingName in settingNames)
            {
                if (!node.Settings.TryGetValue(settingName, out var template)) continue;
                if (node.Type == "connector")
                {
                    if (string.IsNullOrWhiteSpace(template)) continue;
                    using var document = JsonDocument.Parse(template);
                    foreach (var value in JsonStringValues(document.RootElement))
                    foreach (System.Text.RegularExpressions.Match match in
                             System.Text.RegularExpressions.Regex.Matches(value, @"\{\{\s*((?!steps\.)[a-zA-Z0-9_-]{1,200})\s*\}\}"))
                        yield return (node.Title, match.Groups[1].Value);
                }
                else
                {
                    foreach (System.Text.RegularExpressions.Match match in
                             System.Text.RegularExpressions.Regex.Matches(template, @"\{\{\s*((?!steps\.)[a-zA-Z0-9_-]{1,200})\s*\}\}"))
                        yield return (node.Title, match.Groups[1].Value);
                }
            }
        }
    }

    public IEnumerable<(string NodeTitle, string FieldKey)> DataUpdateFieldReferences()
    {
        foreach (var node in _nodes.Values.Where(node => node.Type == "data-update"))
        {
            using var updates = JsonDocument.Parse(node.Settings["updates"]);
            foreach (var property in updates.RootElement.EnumerateObject())
                yield return (node.Title, property.Name);
        }
    }

    private static IEnumerable<string> JsonStringValues(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            foreach (var child in JsonStringValues(property.Value))
                yield return child;
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            foreach (var child in JsonStringValues(item))
                yield return child;
        }
        else if (value.ValueKind == JsonValueKind.String)
            yield return value.GetString() ?? string.Empty;
    }

    public IEnumerable<Guid> ConnectorReferences() => _nodes.Values
        .Where(node => node.Type == "connector")
        .Select(node => Guid.Parse(node.Settings["connectorId"]));

    public IEnumerable<(string NodeTitle, string FieldKey)> ConditionFieldReferences()
    {
        foreach (var node in _nodes.Values.Where(node => node.Type == "condition"))
            if (node.Settings.TryGetValue("field", out var fieldKey) && !IsStepOutputKey(fieldKey))
                yield return (node.Title, fieldKey);
    }

    public IEnumerable<StepOutputReference> StepOutputReferences() => GetStepOutputReferences(_nodes);

    private static IEnumerable<StepOutputReference> GetStepOutputReferences(IReadOnlyDictionary<string, Node> nodes)
    {
        foreach (var node in nodes.Values)
        {
            if (node.Type == "condition" && node.Settings.TryGetValue("field", out var fieldKey) && IsStepOutputKey(fieldKey))
                yield return new(node.Id, node.Title, fieldKey[6..]);

            var settings = node.Type switch
            {
                "email" => new[] { "recipient", "subject", "body" },
                "alert" => new[] { "recipient", "message" },
                "connector" => new[] { "payloadTemplate" },
                _ => Array.Empty<string>()
            };
            foreach (var settingName in settings)
            {
                if (!node.Settings.TryGetValue(settingName, out var template) || string.IsNullOrWhiteSpace(template)) continue;
                foreach (System.Text.RegularExpressions.Match match in
                    System.Text.RegularExpressions.Regex.Matches(template, @"\{\{\s*steps\.([a-zA-Z][a-zA-Z0-9_-]{0,99})\s*\}\}"))
                    yield return new(node.Id, node.Title, match.Groups[1].Value);
            }
        }
    }

    private static bool IsStepOutputKey(string field) =>
        System.Text.RegularExpressions.Regex.IsMatch(field, @"\Asteps\.[a-zA-Z][a-zA-Z0-9_-]{0,99}\z");

    private static IReadOnlyList<ConnectorResponseMapping> ParseConnectorResponseMappings(
        string nodeTitle, IReadOnlyDictionary<string, string> settings)
    {
        if (!settings.TryGetValue("responseMappings", out var json) || string.IsNullOrWhiteSpace(json)) return [];
        if (System.Text.Encoding.UTF8.GetByteCount(json) > 16_000)
            throw new ArgumentException($"Integration node '{nodeTitle}' response mappings cannot exceed 16 KB.");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 20)
                throw new ArgumentException($"Integration node '{nodeTitle}' must define an array of up to 20 response mappings.");
            var mappings = new List<ConnectorResponseMapping>();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mapping in document.RootElement.EnumerateArray())
            {
                if (mapping.ValueKind != JsonValueKind.Object ||
                    !mapping.TryGetProperty("path", out var pathValue) || pathValue.ValueKind != JsonValueKind.String ||
                    !mapping.TryGetProperty("key", out var keyValue) || keyValue.ValueKind != JsonValueKind.String)
                    throw new ArgumentException($"Integration node '{nodeTitle}' response mappings require string path and key values.");
                var path = pathValue.GetString() ?? string.Empty;
                var key = keyValue.GetString() ?? string.Empty;
                var segments = path.Split('.', StringSplitOptions.None);
                if (path.Length > 200 || segments.Length is < 1 or > 10 || segments.Any(segment =>
                        !System.Text.RegularExpressions.Regex.IsMatch(segment, @"\A[a-zA-Z0-9_-]{1,80}\z")) ||
                    !System.Text.RegularExpressions.Regex.IsMatch(key, @"\A[a-zA-Z][a-zA-Z0-9_-]{0,99}\z") || !keys.Add(key))
                    throw new ArgumentException($"Integration node '{nodeTitle}' has an invalid or duplicate response mapping path/key.");
                mappings.Add(new(path, key));
            }
            return mappings;
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"Integration node '{nodeTitle}' response mappings must contain valid JSON.", exception);
        }
    }

    private static void ValidateStepOutputReferences(IReadOnlyDictionary<string, Node> nodes,
        IReadOnlyList<Edge> edges, IReadOnlyCollection<string> outputKeys)
    {
        var producerByKey = nodes.Values.Where(node => node.Type == "connector")
            .SelectMany(node => ParseConnectorResponseMappings(node.Title, node.Settings)
                .Select(mapping => (Key: mapping.Key, Node: node)))
            .ToDictionary(item => item.Key, item => item.Node, StringComparer.OrdinalIgnoreCase);
        var adjacency = nodes.Keys.ToDictionary(id => id, id => edges.Where(edge => EndpointNode(edge.Source, nodes) == id)
            .Select(edge => EndpointNode(edge.Target, nodes)).ToArray(), StringComparer.Ordinal);
        foreach (var reference in GetStepOutputReferences(nodes))
        {
            if (!outputKeys.Contains(reference.Key, StringComparer.OrdinalIgnoreCase) || !producerByKey.TryGetValue(reference.Key, out var producer))
                throw new ArgumentException($"Workflow node '{reference.NodeTitle}' references unmapped integration output 'steps.{reference.Key}'.");
            if (producer.Id == reference.NodeId)
                throw new ArgumentException($"Integration node '{reference.NodeTitle}' cannot reference its own response mapping.");

            bool CanReach(string start, string target, string? excluded)
            {
                var pending = new Stack<string>(); var visited = new HashSet<string>(StringComparer.Ordinal); pending.Push(start);
                while (pending.TryPop(out var current))
                {
                    if (current == excluded || !visited.Add(current)) continue;
                    if (current == target) return true;
                    foreach (var next in adjacency[current]) pending.Push(next);
                }
                return false;
            }

            if (!CanReach(producer.Id, reference.NodeId, null) || CanReach(nodes.Values.Single(node => node.Type == "trigger").Id, reference.NodeId, producer.Id))
                throw new ArgumentException($"Integration output 'steps.{reference.Key}' must be produced before every path to workflow node '{reference.NodeTitle}'.");
        }
    }

    public static bool HasGraph(string definitionJson)
    {
        using var json = JsonDocument.Parse(definitionJson);
        if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
        return json.RootElement.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array;
    }

    public static WorkflowGraphInterpreter Parse(string definitionJson)
    {
        using var json = JsonDocument.Parse(definitionJson);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("nodes", out var nodeArray) || nodeArray.ValueKind != JsonValueKind.Array ||
            !root.TryGetProperty("connections", out var edgeArray) || edgeArray.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Workflow graph requires nodes and connections arrays.");
        if (nodeArray.GetArrayLength() is < 1 or > 256 || edgeArray.GetArrayLength() > 1024)
            throw new ArgumentException("Workflow graph must contain at most 256 nodes and 1024 connections.");

        var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var element in nodeArray.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) throw new ArgumentException("Every workflow node must be a JSON object.");
            var id = String(element, "id");
            var type = String(element, "type");
            var title = String(element, "title");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || string.IsNullOrWhiteSpace(type) || type.Length > 32 ||
                string.IsNullOrWhiteSpace(title) || title.Length > 200)
                throw new ArgumentException("Every workflow node requires an id (up to 200 characters), type, and title (up to 200 characters).");
            if (type is not ("trigger" or "condition" or "approval" or "email" or "alert" or "connector" or "data-update" or "delay" or "parallel-fork" or "parallel-join" or "end"))
                throw new ArgumentException($"Workflow node type '{type}' is not executable.");
            var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (element.TryGetProperty("settings", out var values) && values.ValueKind == JsonValueKind.Object)
                foreach (var property in values.EnumerateObject())
                {
                    if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                        throw new ArgumentException($"Setting '{property.Name}' on workflow node '{title}' must be a scalar value.");
                    settings[property.Name] = property.Value.ToString();
                }
            else if (element.TryGetProperty("settings", out _))
                throw new ArgumentException($"Settings for workflow node '{title}' must be a JSON object.");
            if (type == "condition") ValidateCondition(title, settings);
            if (type == "trigger" && (settings.GetValueOrDefault("event") ?? "record-created") is not
                ("record-created" or "record-updated" or "manual"))
                throw new ArgumentException($"Trigger node '{title}' uses an unsupported event.");
            if (type == "trigger" && settings.TryGetValue("objectId", out var triggerObjectId) &&
                !string.IsNullOrWhiteSpace(triggerObjectId) && !Guid.TryParse(triggerObjectId, out _))
                throw new ArgumentException($"Trigger node '{title}' has an invalid data object id.");
            if (type is "email" or "alert") ValidateAction(type, title, settings);
            if (type == "data-update") ValidateDataUpdate(title, settings);
            if (type == "connector" && (!settings.TryGetValue("connectorId", out var connectorId) ||
                !Guid.TryParse(connectorId, out _)))
                throw new ArgumentException($"Integration node '{title}' requires a valid connectorId.");
            if (type == "connector" && settings.TryGetValue("payloadTemplate", out var payloadTemplate) &&
                !string.IsNullOrWhiteSpace(payloadTemplate))
            {
                if (System.Text.Encoding.UTF8.GetByteCount(payloadTemplate) > 32_000)
                    throw new ArgumentException($"Integration node '{title}' request template cannot exceed 32 KB.");
                try
                {
                    using var template = JsonDocument.Parse(payloadTemplate);
                    if (template.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                        throw new ArgumentException($"Integration node '{title}' request template must be a JSON object or array.");
                }
                catch (JsonException exception)
                {
                    throw new ArgumentException($"Integration node '{title}' request template must contain valid JSON.", exception);
                }
            }
            if (type == "connector")
            {
                var responseMappings = ParseConnectorResponseMappings(title, settings);
                if (settings.TryGetValue("sampleResponse", out var sampleResponse) && !string.IsNullOrWhiteSpace(sampleResponse))
                {
                    if (System.Text.Encoding.UTF8.GetByteCount(sampleResponse) > 32_000)
                        throw new ArgumentException($"Integration node '{title}' sample response cannot exceed 32 KB.");
                    try
                    {
                        using var sample = JsonDocument.Parse(sampleResponse);
                        if (sample.RootElement.ValueKind != JsonValueKind.Object)
                            throw new ArgumentException($"Integration node '{title}' sample response must be a JSON object.");
                        if (responseMappings.Count > 0)
                        {
                            try { ApplyConnectorResponseMappings(new(id, type, title, settings), new ExecutionState(), sampleResponse); }
                            catch (InvalidOperationException exception)
                            {
                                throw new ArgumentException($"Integration node '{title}' sample response does not satisfy its response mappings: {exception.Message}", exception);
                            }
                        }
                    }
                    catch (JsonException exception)
                    {
                        throw new ArgumentException($"Integration node '{title}' sample response must contain valid JSON.", exception);
                    }
                }
            }
            if (type == "delay" && (!settings.TryGetValue("delayMinutes", out var delayText) ||
                !int.TryParse(delayText, NumberStyles.None, CultureInfo.InvariantCulture, out var delayMinutes) ||
                delayMinutes is < 1 or > 43200))
                throw new ArgumentException($"Delay node '{title}' must specify a duration between 1 minute and 30 days.");
            if (type == "end" && settings.TryGetValue("outcome", out var terminalOutcome) && terminalOutcome.Trim().Length > 120)
                throw new ArgumentException($"End node '{title}' outcome cannot exceed 120 characters.");
            if (!nodes.TryAdd(id, new(id, type, title, settings))) throw new ArgumentException($"Workflow node id '{id}' is duplicated.");
        }
        foreach (var approval in nodes.Values.Where(x => x.Type == "approval"))
            ValidateAssigneeExpressions(approval, ApprovalLevels(approval));
        var outputKeys = nodes.Values.Where(node => node.Type == "connector")
            .SelectMany(node => ParseConnectorResponseMappings(node.Title, node.Settings).Select(mapping => mapping.Key))
            .ToArray();
        if (outputKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outputKeys.Length)
            throw new ArgumentException("Integration response mapping keys must be unique across the workflow.");

        var edges = new List<Edge>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in edgeArray.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) throw new ArgumentException("Every workflow connection must be a JSON object.");
            var id = String(element, "id");
            var source = String(element, "source");
            var target = String(element, "target");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target) || !ids.Add(id) || !nodes.Keys.Any(key => source.StartsWith(key + "-", StringComparison.Ordinal)) || !nodes.Keys.Any(key => target.StartsWith(key + "-", StringComparison.Ordinal)))
                throw new ArgumentException("Every workflow connection must have a unique id and connect existing nodes.");
            var sourceNodeId = EndpointNode(source, nodes);
            var sourcePort = source[(sourceNodeId.Length + 1)..];
            var targetNodeId = EndpointNode(target, nodes);
            var targetPort = target[(targetNodeId.Length + 1)..];
            var sourceNode = nodes[sourceNodeId];
            var validSourcePort = sourceNode.Type switch
            {
                "trigger" or "email" or "alert" or "connector" or "data-update" or "delay" => sourcePort == "out",
                "condition" => sourcePort is "yes" or "no",
                "approval" => sourcePort is "approved" or "rejected" or "returned",
                "parallel-fork" or "parallel-join" => sourcePort == "out",
                _ => false
            };
            if (!validSourcePort || targetPort != "in") throw new ArgumentException("Workflow connections must use valid source and input ports.");
            edges.Add(new(id, source, target, String(element, "label")));
        }

        var starts = nodes.Values.Where(x => x.Type == "trigger").ToArray();
        if (starts.Length != 1) throw new ArgumentException("An executable workflow must have exactly one trigger.");
        if (!nodes.Values.Any(x => x.Type == "end")) throw new ArgumentException("An executable workflow must have at least one end node.");
        foreach (var node in nodes.Values)
        {
            var outgoing = edges.Where(x => EndpointNode(x.Source, nodes) == node.Id).ToArray();
            if (node.Type == "end" && outgoing.Length != 0) throw new ArgumentException($"End node '{node.Title}' cannot have outgoing connections.");

            if (node.Type is "trigger" or "approval" or "email" or "alert" or "connector" or "data-update" or "delay" or "parallel-fork" or "parallel-join" && !outgoing.Any(x => Output(node, x.Source) == "approved" || Output(node, x.Source) == "out"))
                throw new ArgumentException($"Node '{node.Title}' has no continuation connection.");

            if (node.Type == "condition" && (!outgoing.Any(x => Output(node, x.Source) == "yes") || !outgoing.Any(x => Output(node, x.Source) == "no")))
                throw new ArgumentException($"Condition '{node.Title}' must connect both yes and no branches.");

            if (node.Type is "trigger" or "approval" or "email" or "alert" or "connector" or "data-update" or "delay" or "parallel-join" && outgoing.Count(x => Output(node, x.Source) == "approved" || Output(node, x.Source) == "out") != 1)
                throw new ArgumentException($"Node '{node.Title}' must have exactly one continuation for its completed outcome.");

            if (node.Type == "parallel-fork" && outgoing.Count(x => Output(node, x.Source) == "out") < 2)
                throw new ArgumentException($"Parallel fork '{node.Title}' must have at least two outgoing branches.");

            if (node.Type == "parallel-join" && (!node.Settings.TryGetValue("forkId", out var forkId) || !nodes.TryGetValue(forkId, out var fork) || fork.Type != "parallel-fork" || outgoing.Length != 1 || edges.Count(x => EndpointNode(x.Target, nodes) == node.Id) < 2))
                throw new ArgumentException($"Parallel join '{node.Title}' must reference a parallel fork, have at least two incoming branches and exactly one continuation.");

            if (node.Type == "approval" && outgoing.Count(x => Output(node, x.Source) == "rejected") != 1)
                throw new ArgumentException($"Approval '{node.Title}' must connect both approved and rejected outcomes.");

            if (node.Type == "approval" && outgoing.Count(x => Output(node, x.Source) == "returned") > 1)
                throw new ArgumentException($"Approval '{node.Title}' can have at most one return-for-correction connection.");

            if (node.Type == "condition" && (outgoing.Count(x => Output(node, x.Source) == "yes") != 1 || outgoing.Count(x => Output(node, x.Source) == "no") != 1))
                throw new ArgumentException($"Condition '{node.Title}' must have exactly one connection for each branch.");
        }
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(); pending.Push(starts[0].Id);
        while (pending.TryPop(out var current))
        {
            if (!reachable.Add(current)) continue;
            foreach (var edge in edges.Where(x => EndpointNode(x.Source, nodes) == current)) pending.Push(EndpointNode(edge.Target, nodes));
        }
        if (reachable.Count != nodes.Count) throw new ArgumentException("Every workflow node must be reachable from its trigger.");
        ValidateStepOutputReferences(nodes, edges, outputKeys);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        bool HasCycle(string id)
        {
            if (visited.Contains(id)) return false;
            if (!visiting.Add(id)) return true;
            foreach (var edge in edges.Where(x => EndpointNode(x.Source, nodes) == id))
                if (HasCycle(EndpointNode(edge.Target, nodes))) return true;
            visiting.Remove(id);
            visited.Add(id);
            return false;
        }
        if (nodes.Keys.Any(HasCycle)) throw new ArgumentException("Workflow graph cycles are not supported yet.");
        ValidateParallelPairs(nodes, edges);
        return new(nodes, edges);
    }

    public static bool MatchesRecordEvent(string definitionJson, string recordEvent, Guid objectId)
    {
        var graph = Parse(definitionJson);
        var trigger = graph._nodes.Values.Single(node => node.Type == "trigger");
        var configuredEvent = trigger.Settings.GetValueOrDefault("event") ?? "record-created";
        var configuredObjectId = trigger.Settings.GetValueOrDefault("objectId");
        if (!string.IsNullOrWhiteSpace(configuredObjectId) &&
            (!Guid.TryParse(configuredObjectId, out var expectedObjectId) || expectedObjectId != objectId)) return false;
        var expected = recordEvent switch
        {
            "record.created" => "record-created",
            "record.updated" => "record-updated",
            _ => string.Empty
        };
        return expected.Length > 0 && string.Equals(configuredEvent, expected, StringComparison.Ordinal);
    }

    public BuilderWorkflowTask? Start(Guid tenantId, string recordJson)
        => StartTasks(tenantId, recordJson).FirstOrDefault();

    public IReadOnlyList<BuilderWorkflowTask> StartTasks(Guid tenantId, string recordJson)
        => StartExecution(tenantId, recordJson).Tasks;

    public GraphExecutionResult StartExecution(Guid tenantId, string recordJson)
    {
        var trigger = _nodes.Values.Single(x => x.Type == "trigger");
        var next = Next(trigger, "out");
        return AdvanceExecution(tenantId, next, recordJson, new([]), "{}");
    }

    /// <summary>Runs a side-effect-free preview of the graph using supplied sample data and simulated approval decisions.</summary>
    public SimulationResult Simulate(string recordJson, IReadOnlyDictionary<string, string>? approvalOutcomes = null)
    {
        using var data = JsonDocument.Parse(recordJson);
        if (data.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Simulation data must be a JSON object.");

        if (approvalOutcomes is not null)
        {
            var allowedDecisionKeys = ApprovalSimulationDecisionKeys(recordJson).ToHashSet(StringComparer.Ordinal);
            foreach (var node in _nodes.Values.Where(node => node.Type == "approval"))
            {
                var levels = ApprovalLevels(node);
                if (levels.Count == 1 && ResolveAssignees(levels[0].AssignedTo!, data.RootElement, node.Title).Count == 1)
                    allowedDecisionKeys.Add(node.Id);
            }

            foreach (var (key, decision) in approvalOutcomes)
            {
                if (!allowedDecisionKeys.Contains(key))
                    throw new ArgumentException($"Approval decision key '{key}' does not match an approver in this workflow.");
                var normalizedDecision = decision?.Trim();
                if (string.IsNullOrWhiteSpace(normalizedDecision) ||
                    !(string.Equals(normalizedDecision, "approved", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(normalizedDecision, "rejected", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(normalizedDecision, "returned", StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"Approval decision for '{key}' must be approved, rejected, or returned.");
            }
        }

        var simulationState = new ExecutionState();
        var trace = new List<SimulationStep>();
        var trigger = _nodes.Values.Single(x => x.Type == "trigger");
        trace.Add(new(trigger.Id, trigger.Title, trigger.Type, "started"));
        var queue = new Queue<ExecutionToken>();
        if (Next(trigger, "out") is { } first) queue.Enqueue(new(first.Id, new([])));
        var arrivals = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var waitingApprovals = new List<string>();
        var approvalLevelIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        var endOutcomes = new List<string>();
        string? outcome = null;
        while (queue.TryDequeue(out var token))
        {
            var current = _nodes[token.NodeId];
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var visitedApprovalLevels = new Dictionary<string, int>(StringComparer.Ordinal);
            while (true)
            {
                var approvalLevelIndex = approvalLevelIndexes.GetValueOrDefault(current.Id);
                if (!visited.Add(current.Id) &&
                    (current.Type != "approval" ||
                     !visitedApprovalLevels.TryGetValue(current.Id, out var previousApprovalLevel) ||
                     approvalLevelIndex <= previousApprovalLevel) || visited.Count > _nodes.Count)
                    throw new InvalidOperationException("Workflow graph contains a cycle; simulation stopped.");
                if (current.Type == "approval") visitedApprovalLevels[current.Id] = approvalLevelIndex;
                if (current.Type == "end")
                {
                    if (token.Context.Forks.Count > 0)
                        throw new InvalidOperationException($"Parallel branch reached end node '{current.Title}' before its matching join.");
                    outcome = EndOutcome(current);
                    endOutcomes.Add(outcome);
                    trace.Add(new(current.Id, current.Title, current.Type, outcome));
                    break;
                }
                if (current.Type == "parallel-fork")
                {
                    trace.Add(new(current.Id, current.Title, current.Type, "forked"));
                    foreach (var edge in Outgoing(current, "out"))
                        queue.Enqueue(new(EndpointNode(edge.Target, _nodes), new([.. token.Context.Forks, new TokenFrame(current.Id, edge.Id)])));
                    break;
                }
                if (current.Type == "parallel-join")
                {
                    if (token.Context.Forks.Count == 0 || current.Settings.GetValueOrDefault("forkId") != token.Context.Forks[^1].ForkId)
                        throw new InvalidOperationException($"Parallel join '{current.Title}' does not match the active fork.");
                    var frame = token.Context.Forks[^1];
                    if (!arrivals.TryGetValue(frame.ForkId, out var arrived)) arrivals[frame.ForkId] = arrived = new(StringComparer.Ordinal);
                    arrived.Add(frame.BranchId);
                    var expected = Outgoing(_nodes[frame.ForkId], "out").Select(edge => edge.Id).ToHashSet(StringComparer.Ordinal);
                    if (!expected.SetEquals(arrived))
                    {
                        trace.Add(new(current.Id, current.Title, current.Type, $"waiting-for-branches ({arrived.Count}/{expected.Count})"));
                        break;
                    }
                    arrivals.Remove(frame.ForkId);
                    trace.Add(new(current.Id, current.Title, current.Type, "joined"));
                    current = Next(current, "out") ?? throw new InvalidOperationException($"Parallel join '{current.Title}' has no continuation.");
                    token = new(current.Id, new(token.Context.Forks.GetRange(0, token.Context.Forks.Count - 1)));
                    continue;
                }
                if (current.Type == "condition")
                {
                    var branch = Evaluate(current, data.RootElement, simulationState.MappedOutputs) ? "yes" : "no";
                    trace.Add(new(current.Id, current.Title, current.Type, branch));
                    current = Next(current, branch) ?? throw new InvalidOperationException($"Condition '{current.Title}' has no selected continuation.");
                    continue;
                }
                if (current.Type == "approval")
                {
                    var levels = ApprovalLevels(current);
                    var legacyOutcomeKey = current.Id;
                    string? configuredLevel = null;
                    if (approvalOutcomes is not null && approvalOutcomes.TryGetValue(legacyOutcomeKey, out var nodeOutcome))
                    {
                        if (string.IsNullOrWhiteSpace(nodeOutcome))
                            throw new ArgumentException($"Approval outcome for '{current.Title}' cannot be empty.");
                        configuredLevel = nodeOutcome;
                    }
                    var suppliedLevelIndex = approvalLevelIndex;
                    var level = levels[suppliedLevelIndex];
                    var assignees = ResolveAssignees(level.AssignedTo!, data.RootElement, current.Title);
                    var decisions = new string?[assignees.Count];
                    if (configuredLevel is not null)
                    {
                        if (assignees.Count != 1 || levels.Count != 1)
                            throw new ArgumentException($"Approval '{current.Title}' has multiple assignees or levels; use nodeId|levelIndex|assignee keys.");
                        decisions[0] = configuredLevel;
                    }
                    else if (approvalOutcomes is not null)
                    {
                        for (var assigneeIndex = 0; assigneeIndex < assignees.Count; assigneeIndex++)
                        {
                            var assignee = assignees[assigneeIndex];
                            if (approvalOutcomes.TryGetValue($"{current.Id}|{suppliedLevelIndex}|{assignee}", out var decision))
                            {
                                if (string.IsNullOrWhiteSpace(decision))
                                    throw new ArgumentException($"Approval outcome for '{current.Title}' and assignee '{assignee}' cannot be empty.");
                                decisions[assigneeIndex] = decision;
                            }
                        }
                    }

                    var decidedCount = decisions.Count(decision => decision is not null);
                    if (decidedCount == 0)
                    {
                        trace.Add(new(current.Id, current.Title, current.Type, "awaiting-decision"));
                        waitingApprovals.Add(current.Id);
                        break;
                    }
                    var normalizedDecisions = decisions.Select(decision => decision?.Trim().ToLowerInvariant()).ToArray();
                    if (normalizedDecisions.Any(approvalOutcome => approvalOutcome is not null &&
                        approvalOutcome is not ("approved" or "rejected" or "returned")))
                        throw new ArgumentException($"Approval outcomes for '{current.Title}' must be approved, rejected, or returned.");
                    var allAssigneesDecided = decidedCount == assignees.Count;
                    string? approvalOutcome;
                    if (level.Mode == "any")
                    {
                        approvalOutcome = null;
                        // With no timestamps, apply supplied decisions in the configured
                        // assignee order. A rejection waits while any approver is unresolved;
                        // a later approval or return then determines the runtime outcome.
                        for (var index = 0; index < normalizedDecisions.Length; index++)
                        {
                            var decision = normalizedDecisions[index];
                            if (decision is "approved" or "returned")
                            {
                                approvalOutcome = decision;
                                break;
                            }
                            if (decision == "rejected" && allAssigneesDecided)
                                approvalOutcome = "rejected";
                        }
                    }
                    else
                    {
                        var terminalDecision = normalizedDecisions.FirstOrDefault(value => value is "rejected" or "returned");
                        approvalOutcome = terminalDecision ?? (allAssigneesDecided && normalizedDecisions.All(value => value == "approved")
                            ? "approved" : null);
                    }
                    if (approvalOutcome is null)
                    {
                        trace.Add(new(current.Id, current.Title, current.Type,
                            $"awaiting-approvers ({decidedCount}/{assignees.Count})"));
                        waitingApprovals.Add(current.Id);
                        break;
                    }
                    trace.Add(new(current.Id, current.Title, current.Type, approvalOutcome));
                    if (approvalOutcome == "approved" && suppliedLevelIndex + 1 < levels.Count)
                    {
                        approvalLevelIndexes[current.Id] = suppliedLevelIndex + 1;
                        trace.Add(new(current.Id, current.Title, current.Type, $"next-level ({suppliedLevelIndex + 2}/{levels.Count})"));
                        continue;
                    }
                    current = Next(current, approvalOutcome) ?? throw new InvalidOperationException($"Approval '{current.Title}' has no '{approvalOutcome}' connection.");
                    continue;
                }
                if (current.Type is "email" or "alert" or "connector" or "data-update" or "delay")
                {
                    _ = BuildAction(current, data.RootElement, null, simulationState.MappedOutputs);
                    if (current.Type == "connector")
                    {
                        var mappings = ParseConnectorResponseMappings(current.Title, current.Settings);
                        if (mappings.Count > 0)
                        {
                            if (!current.Settings.TryGetValue("sampleResponse", out var sampleResponse) || string.IsNullOrWhiteSpace(sampleResponse))
                                return new("invalid", trace, Message: $"Add a sample response for integration '{current.Title}' to preview its mapped outputs.");
                            ApplyConnectorResponseMappings(current, simulationState, sampleResponse);
                        }
                    }
                    trace.Add(new(current.Id, current.Title, current.Type, current.Type == "delay" ? "scheduled" : "queued"));
                    current = Next(current, "out") ?? throw new InvalidOperationException($"Action '{current.Title}' has no continuation.");
                    continue;
                }
                throw new InvalidOperationException($"Node type '{current.Type}' cannot be simulated.");
            }
        }
        if (waitingApprovals.Count > 0)
        {
            var expectedKeys = waitingApprovals.Distinct(StringComparer.Ordinal).SelectMany(nodeId =>
            {
                var node = _nodes[nodeId];
                var levelIndex = approvalLevelIndexes.GetValueOrDefault(nodeId);
                return ResolveAssignees(ApprovalLevels(node)[levelIndex].AssignedTo!, data.RootElement, node.Title)
                    .Select(assignee => $"{nodeId}|{levelIndex}|{assignee}")
                    .Where(key => approvalOutcomes is null || !approvalOutcomes.ContainsKey(key));
            }).ToArray();
            return new("waiting", trace, waitingApprovals[0], waitingApprovals.Count == 1
                ? "Supply an outcome for each required approver in the active approval level."
                : $"Supply outcomes for the active approval levels at {waitingApprovals.Count} pending approval nodes.",
                ExpectedDecisionKeys: expectedKeys);
        }
        return arrivals.Count == 0
            ? new("completed", trace, Outcome: endOutcomes.Count switch
            {
                0 => outcome,
                1 => endOutcomes[0],
                _ => string.Join("; ", endOutcomes.Distinct(StringComparer.Ordinal))
            })
            : new("waiting", trace, arrivals.Keys.First(), "Waiting for all parallel branches to reach their join.");
    }

    public BuilderWorkflowTask? Continue(Guid tenantId, string nodeId, string outcome, string recordJson)
    {
        if (!_nodes.TryGetValue(nodeId, out var node) || node.Type != "approval")
            throw new InvalidOperationException("The active workflow task does not map to an approval node.");
        var next = Next(node, outcome) ?? throw new InvalidOperationException($"Approval node '{node.Title}' has no '{outcome}' connection.");
        return AdvanceExecution(tenantId, next, recordJson, new([]), "{}").Tasks.FirstOrDefault();
    }

    public BuilderWorkflowTask? ContinueApprovalLevel(Guid tenantId, string nodeId, int level, string outcome, string recordJson)
        => ContinueApprovalLevelTasks(tenantId, nodeId, level, outcome, recordJson).FirstOrDefault();

    public IReadOnlyList<BuilderWorkflowTask> ContinueApprovalLevelTasks(Guid tenantId, string nodeId, int level, string outcome, string recordJson)
        => ContinueApprovalLevelExecution(tenantId, nodeId, level, outcome, recordJson).Tasks;

    public GraphExecutionResult ContinueApprovalLevelExecution(Guid tenantId, string nodeId, int level, string outcome, string recordJson,
        string? executionContextJson = null, string? executionStateJson = null)
    {
        if (!_nodes.TryGetValue(nodeId, out var node) || node.Type != "approval")
            throw new InvalidOperationException("The active workflow task does not map to an approval node.");
        using var record = JsonDocument.Parse(recordJson);
        if (record.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Workflow trigger data must be a JSON object.");
        if (outcome == "approved" && level + 1 < ApprovalLevels(node).Count)
            return new(false, CreateApprovalTasks(tenantId, node, level + 1, record.RootElement, executionContextJson), [], ExecutionStateJson: executionStateJson ?? "{}");
        var next = Next(node, outcome) ?? throw new InvalidOperationException($"Approval node '{node.Title}' has no '{outcome}' connection.");
        return AdvanceExecution(tenantId, next, recordJson, ReadTokenContext(executionContextJson), executionStateJson ?? "{}");
    }

    public GraphExecutionResult ContinueAction(Guid tenantId, string nodeId, string recordJson,
        string? executionContextJson = null, string? executionStateJson = null, string? connectorResponseJson = null)
    {
        if (!_nodes.TryGetValue(nodeId, out var node) || node.Type is not ("email" or "alert" or "connector" or "data-update" or "delay"))
            throw new InvalidOperationException("The completed workflow action does not map to a supported action node.");
        var next = Next(node, "out") ?? throw new InvalidOperationException($"Action node '{node.Title}' has no continuation connection.");
        var state = ReadExecutionState(executionStateJson);
        if (node.Type == "connector" && ParseConnectorResponseMappings(node.Title, node.Settings).Count > 0)
        {
            if (connectorResponseJson is null)
                throw new InvalidOperationException($"Integration node '{node.Title}' did not return the JSON response required by its mappings.");
            ApplyConnectorResponseMappings(node, state, connectorResponseJson);
        }
        return AdvanceExecution(tenantId, next, recordJson, ReadTokenContext(executionContextJson), WriteExecutionState(state));
    }

    public (int Level, string GroupId, string Mode) ApprovalTaskContext(string? value)
    {
        var parts = (value ?? "").Split('|', StringSplitOptions.TrimEntries);
        var level = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        return (level, parts.Length > 1 ? parts[1] : "legacy", parts.Length > 2 ? parts[2] : "all");
    }

    public static ParallelApprovalAction ResolveParallelApproval(string mode, string outcome, int unresolvedApprovers)
    {
        if (outcome == "rejected")
            return mode == "any" && unresolvedApprovers > 0
                ? ParallelApprovalAction.AwaitingOthers
                : ParallelApprovalAction.AdvanceRejected;
        if (outcome == "returned") return ParallelApprovalAction.AdvanceReturned;
        if (outcome != "approved") throw new ArgumentException("Approval outcome must be approved, rejected, or returned.");
        if (mode == "any" || unresolvedApprovers <= 0) return ParallelApprovalAction.AdvanceApproved;
        if (mode == "all") return ParallelApprovalAction.AwaitingOthers;
        throw new ArgumentException("Approval mode must be all or any.");
    }

    public bool RequiresRequesterSeparation(string nodeId, int level)
    {
        if (!_nodes.TryGetValue(nodeId, out var node) || node.Type != "approval")
            throw new InvalidOperationException("The active workflow task does not map to an approval node.");
        var levels = ApprovalLevels(node);
        return levels[Math.Clamp(level, 0, levels.Count - 1)].PreventRequesterApproval;
    }

    private GraphExecutionResult AdvanceExecution(Guid tenantId, Node? startNode, string recordJson,
        TokenContext rootContext, string executionStateJson)
    {
        using var data = JsonDocument.Parse(recordJson);
        var actions = new List<PlannedAction>();
        var tasks = new List<BuilderWorkflowTask>();
        var state = ReadExecutionState(executionStateJson);
        var queue = new Queue<ExecutionToken>();
        if (startNode is not null) queue.Enqueue(new(startNode.Id, rootContext));
        string? outcome = null;
        while (queue.TryDequeue(out var token))
        {
            var current = _nodes[token.NodeId];
            var path = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                if (!path.Add(current.Id) || path.Count > _nodes.Count)
                    throw new InvalidOperationException("Workflow graph contains a cycle; cyclic execution is not supported.");
                if (current.Type == "end")
                {
                    if (token.Context.Forks.Count > 0)
                        throw new InvalidOperationException($"Parallel branch reached end node '{current.Title}' before its matching join.");
                    outcome = EndOutcome(current);
                    break;
                }
                if (current.Type == "approval")
                {
                    tasks.AddRange(CreateApprovalTasks(tenantId, current, 0, data.RootElement, WriteTokenContext(token.Context)));
                    break;
                }
                if (current.Type is "email" or "alert" or "connector" or "data-update" or "delay")
                {
                    actions.Add(BuildAction(current, data.RootElement, WriteTokenContext(token.Context), state.MappedOutputs));
                    break;
                }
                if (current.Type == "parallel-fork")
                {
                    var branches = Outgoing(current, "out");
                    if (branches.Count < 2) throw new InvalidOperationException($"Parallel fork '{current.Title}' has fewer than two branches.");
                    state.JoinArrivals[current.Id] = new(StringComparer.Ordinal);
                    foreach (var edge in branches)
                    {
                        var context = new TokenContext([.. token.Context.Forks, new TokenFrame(current.Id, edge.Id)]);
                        queue.Enqueue(new(EndpointNode(edge.Target, _nodes), context));
                    }
                    break;
                }
                if (current.Type == "parallel-join")
                {
                    if (token.Context.Forks.Count == 0)
                        throw new InvalidOperationException($"Parallel join '{current.Title}' was reached by a branch that does not belong to its configured fork.");
                    var frame = token.Context.Forks[^1];
                    if (!string.Equals(current.Settings.GetValueOrDefault("forkId"), frame.ForkId, StringComparison.Ordinal))
                        throw new InvalidOperationException($"Parallel join '{current.Title}' was reached by a branch that does not belong to its configured fork.");
                    if (!state.JoinArrivals.TryGetValue(frame.ForkId, out var arrived))
                        throw new InvalidOperationException($"Parallel fork '{frame.ForkId}' has no active join state.");
                    arrived.Add(frame.BranchId);
                    var expected = Outgoing(_nodes[frame.ForkId], "out").Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
                    if (!expected.SetEquals(arrived)) break;
                    state.JoinArrivals.Remove(frame.ForkId);
                    var parentContext = new TokenContext(token.Context.Forks.GetRange(0, token.Context.Forks.Count - 1));
                    current = Next(current, "out") ?? throw new InvalidOperationException($"Parallel join '{current.Title}' has no continuation.");
                    token = new(current.Id, parentContext);
                    continue;
                }
                if (current.Type == "condition")
                {
                    var result = Evaluate(current, data.RootElement, state.MappedOutputs);
                    current = Next(current, result ? "yes" : "no") ?? throw new InvalidOperationException($"Condition '{current.Title}' has no selected continuation.");
                    continue;
                }
                current = Next(current, "out") ?? throw new InvalidOperationException($"Node '{current.Title}' has no continuation.");
            }
        }
        var nextState = WriteExecutionState(state);
        var reachedEnd = tasks.Count == 0 && actions.Count == 0 && state.JoinArrivals.Count == 0;
        return new(reachedEnd, tasks, actions, reachedEnd ? outcome : null, nextState, state.JoinArrivals.Count > 0);
    }

    private static string EndOutcome(Node node)
    {
        var configured = node.Settings.GetValueOrDefault("outcome")?.Trim();
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        return node.Title.Length <= 120 ? node.Title : node.Title[..120];
    }

    private static PlannedAction BuildAction(Node node, JsonElement record, string? executionContextJson = null,
        IReadOnlyDictionary<string, string>? mappedOutputs = null)
    {
        string Setting(string key, string fallback = "") => Expand(node.Settings.GetValueOrDefault(key) ?? fallback, record, mappedOutputs);
        var recipient = Setting("recipient");
        if (recipient.Length > 320) throw new ArgumentException($"Action '{node.Title}' recipient exceeds 320 characters after record values were inserted.");
        object payload = node.Type switch
        {
            "email" => BuildEmailPayload(node, recipient, Setting("subject"), Expand(node.Settings.GetValueOrDefault("body") ?? $"Workflow step: {node.Title}", record, mappedOutputs, encodeHtml: true)),
            "alert" => BuildAlertPayload(node, recipient, Setting("message")),
            "connector" => BuildConnectorPayload(node, record, mappedOutputs),
            "data-update" => BuildDataUpdatePayload(node),
            "delay" => new { delayMinutes = DelayMinutes(node) },
            _ => throw new InvalidOperationException($"Node type '{node.Type}' is not a side-effect action.")
        };
        DateTimeOffset? dueAt = node.Type == "delay" ? DateTimeOffset.UtcNow.AddMinutes(DelayMinutes(node)) : null;
        return new(node.Id, node.Type, node.Title, JsonSerializer.Serialize(payload), dueAt, executionContextJson);
    }

    private static int DelayMinutes(Node node) =>
        int.Parse(node.Settings["delayMinutes"], NumberStyles.None, CultureInfo.InvariantCulture);

    private static object BuildDataUpdatePayload(Node node)
    {
        using var updates = JsonDocument.Parse(node.Settings["updates"]);
        return new { updates = updates.RootElement.Clone() };
    }

    private static object BuildConnectorPayload(Node node, JsonElement record, IReadOnlyDictionary<string, string>? mappedOutputs)
    {
        if (!Guid.TryParse(node.Settings.GetValueOrDefault("connectorId"), out var connectorId))
            throw new ArgumentException($"Integration node '{node.Title}' has an invalid connector id.");
        var template = node.Settings.GetValueOrDefault("payloadTemplate");
        var payload = string.IsNullOrWhiteSpace(template) ? record.GetRawText() : ExpandConnectorPayload(template, record, node.Title, mappedOutputs);
        if (System.Text.Encoding.UTF8.GetByteCount(payload) > MaxConnectorPayloadBytes)
            throw new ArgumentException($"Integration node '{node.Title}' request body exceeds 1 MB.");
        return new { connectorId, payloadJson = payload };
    }

    private static string ExpandConnectorPayload(string template, JsonElement record, string nodeTitle,
        IReadOnlyDictionary<string, string>? mappedOutputs)
    {
        using var document = JsonDocument.Parse(template);
        using var stream = new BoundedMemoryStream(MaxConnectorPayloadBytes, nodeTitle);
        using (var writer = new Utf8JsonWriter(stream))
            WriteConnectorTemplate(writer, document.RootElement, record, nodeTitle, mappedOutputs);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteConnectorTemplate(Utf8JsonWriter writer, JsonElement template,
        JsonElement record, string nodeTitle, IReadOnlyDictionary<string, string>? mappedOutputs)
    {
        switch (template.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in template.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    WriteConnectorTemplate(writer, property.Value, record, nodeTitle, mappedOutputs);
                }
                writer.WriteEndObject();
                return;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in template.EnumerateArray())
                    WriteConnectorTemplate(writer, item, record, nodeTitle, mappedOutputs);
                writer.WriteEndArray();
                return;
            case JsonValueKind.String:
                var value = template.GetString() ?? string.Empty;
                var exactField = System.Text.RegularExpressions.Regex.Match(value,
                    @"\A\{\{\s*((?:steps\.)?[a-zA-Z0-9_-]{1,200})\s*\}\}\z");
                if (exactField.Success)
                {
                    var reference = exactField.Groups[1].Value;
                    if (reference.StartsWith("steps.", StringComparison.OrdinalIgnoreCase))
                    {
                        if (mappedOutputs is null || !mappedOutputs.TryGetValue(reference[6..], out var rawValue))
                            throw new ArgumentException($"Integration node '{nodeTitle}' references unavailable mapped output '{reference}'.");
                        using var output = JsonDocument.Parse(rawValue);
                        output.RootElement.WriteTo(writer);
                    }
                    else FindRecordField(record, reference, nodeTitle).WriteTo(writer);
                    return;
                }
                writer.WriteStringValue(Expand(value, record, mappedOutputs));
                return;
            default:
                template.WriteTo(writer);
                return;
        }
    }

    private static JsonElement FindRecordField(JsonElement record, string key, string nodeTitle)
    {
        if (record.ValueKind == JsonValueKind.Object)
            foreach (var property in record.EnumerateObject())
                if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase)) return property.Value;
        throw new ArgumentException($"Integration node '{nodeTitle}' request template references missing record field '{key}'.");
    }

    private static object BuildEmailPayload(Node node, string recipient, string subject, string body)
    {
        if (subject.Length > 200 || subject.Contains('\r') || subject.Contains('\n'))
            throw new ArgumentException($"Email node '{node.Title}' subject is too long or contains a line break after record values were inserted.");
        if (body.Length > 4000) throw new ArgumentException($"Email node '{node.Title}' body exceeds 4000 characters after record values were inserted.");
        return new { recipient, subject, body };
    }

    private static object BuildAlertPayload(Node node, string recipient, string message)
    {
        if (message.Length > 4000) throw new ArgumentException($"Alert node '{node.Title}' message exceeds 4000 characters after record values were inserted.");
        return new { recipient, title = node.Title, message };
    }

    private static string Expand(string value, JsonElement record,
        IReadOnlyDictionary<string, string>? mappedOutputs = null, bool encodeHtml = false) =>
        System.Text.RegularExpressions.Regex.Replace(value, @"\{\{\s*((?:steps\.)?[a-zA-Z0-9_-]{1,200})\s*\}\}", match =>
        {
            var key = match.Groups[1].Value;
            if (key.StartsWith("steps.", StringComparison.OrdinalIgnoreCase))
            {
                if (mappedOutputs is null || !mappedOutputs.TryGetValue(key[6..], out var rawValue))
                    throw new ArgumentException($"Workflow action template references unavailable mapped output '{key}'.");
                using var output = JsonDocument.Parse(rawValue);
                var resolvedOutput = output.RootElement.ValueKind == JsonValueKind.String
                    ? output.RootElement.GetString() ?? string.Empty : output.RootElement.ToString();
                return encodeHtml ? System.Net.WebUtility.HtmlEncode(resolvedOutput) : resolvedOutput;
            }
            if (record.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in record.EnumerateObject())
                    if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase))
                    {
                        if (property.Value.ValueKind == JsonValueKind.Null)
                            throw new ArgumentException($"Workflow action template references null record field '{key}'.");
                        var resolved = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.ToString();
                        return encodeHtml ? System.Net.WebUtility.HtmlEncode(resolved) : resolved;
                    }
            }
            throw new ArgumentException($"Workflow action template references missing record field '{key}'.");
        });

    private static void ValidateDataUpdate(string title, IReadOnlyDictionary<string, string> settings)
    {
        if (!settings.TryGetValue("updates", out var json) || string.IsNullOrWhiteSpace(json) ||
            System.Text.Encoding.UTF8.GetByteCount(json) > 16_000)
            throw new ArgumentException($"Data update node '{title}' requires an updates object up to 16 KB.");
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() is < 1 or > 20)
                throw new ArgumentException($"Data update node '{title}' must contain 1–20 field values.");
            foreach (var property in root.EnumerateObject())
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(property.Name, @"\A[a-zA-Z][a-zA-Z0-9_-]{0,99}\z") ||
                    property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException($"Data update node '{title}' must use valid field keys and non-null scalar values.");
            }
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"Data update node '{title}' updates must be valid JSON.", exception);
        }
    }

    private static void ValidateAction(string type, string title, IReadOnlyDictionary<string, string> settings)
    {
        static string RequiredSetting(IReadOnlyDictionary<string, string> values, string key, string typeName, string titleName, int max) =>
            values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) && value.Length <= max
                ? value
                : throw new ArgumentException($"{typeName} node '{titleName}' requires '{key}' (up to {max} characters).");

        _ = RequiredSetting(settings, "recipient", type, title, 320);
        if (type == "email")
        {
            _ = RequiredSetting(settings, "subject", type, title, 200);
            if (settings.TryGetValue("body", out var body) && body.Length > 4000)
                throw new ArgumentException($"Email node '{title}' body must not exceed 4000 characters.");
        }
        else _ = RequiredSetting(settings, "message", type, title, 4000);
    }

    private static List<BuilderWorkflowTask> CreateApprovalTasks(Guid tenantId, Node node, int level, JsonElement recordData, string? executionContextJson = null)
    {
        var levels = ApprovalLevels(node);
        var current = levels[Math.Clamp(level, 0, levels.Count - 1)];
        var now = DateTimeOffset.UtcNow;
        var groupId = Guid.NewGuid().ToString("N");
        var joinKey = $"{level.ToString(CultureInfo.InvariantCulture)}|{groupId}|{current.Mode}";
        var assignees = ResolveAssignees(current.AssignedTo!, recordData, node.Title);
        return assignees.Select(assignee => new BuilderWorkflowTask
        {
            TenantId = tenantId,
            Name = levels.Count == 1 ? node.Title : current.Name,
            AssignedTo = assignee,
            DueAt = current.DueHours is null ? null : now.AddHours(current.DueHours.Value),
            EscalateAt = current.EscalationHours is null ? null : now.AddHours(current.EscalationHours.Value),
            EscalateTo = string.IsNullOrWhiteSpace(current.EscalateTo)
                ? null
                : ResolveSingleAssignee(current.EscalateTo, recordData, node.Title, "escalation target"),
            BranchKey = node.Id,
            JoinKey = joinKey,
            ExecutionContextJson = executionContextJson,
            Activated = true
        }).ToList();
    }

    private static List<ApprovalLevel> ApprovalLevels(Node node)
    {
        if (node.Settings.TryGetValue("approvalLevels", out var json))
        {
            try
            {
                var levels = JsonSerializer.Deserialize<List<ApprovalLevel>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (levels is { Count: > 0 and <= 20 } && levels.All(IsValidApprovalLevel)) return levels;
                throw new ArgumentException($"Approval node '{node.Title}' must have 1–20 valid approval levels with an assignee for each level.");
            }
            catch (JsonException) { throw new ArgumentException($"Approval node '{node.Title}' has malformed approval levels."); }
        }
        var due = node.Settings.TryGetValue("dueHours", out var dueText) && int.TryParse(dueText, out var dueParsed) ? Math.Clamp(dueParsed, 1, 2160) : (int?)null;
        var escalation = node.Settings.TryGetValue("escalationHours", out var escalationText) && int.TryParse(escalationText, out var escalationParsed) ? Math.Clamp(escalationParsed, 1, 2160) : (int?)null;
        var assignedTo = node.Settings.GetValueOrDefault("assignedTo");
        if (string.IsNullOrWhiteSpace(assignedTo)) throw new ArgumentException($"Approval node '{node.Title}' requires an assigned user or role.");
        var mode = node.Settings.GetValueOrDefault("approvalMode") ?? "all";
        if (mode is not ("all" or "any")) throw new ArgumentException($"Approval node '{node.Title}' has an unsupported approval mode.");
        var escalateTo = node.Settings.GetValueOrDefault("escalateTo");
        if ((escalation is null) != string.IsNullOrWhiteSpace(escalateTo) ||
            (due is not null && escalation is not null && escalation >= due))
            throw new ArgumentException($"Approval node '{node.Title}' must define an escalation target before its due time.");
        return [new(node.Title, assignedTo, due, escalation, escalateTo, true, mode)];
    }

    private sealed record ApprovalLevel(string Name, string? AssignedTo, int? DueHours, int? EscalationHours, string? EscalateTo, bool PreventRequesterApproval = true, string Mode = "all");

    private static bool IsValidApprovalLevel(ApprovalLevel? level)
    {
        if (level is null || string.IsNullOrWhiteSpace(level.Name) || level.Name.Length > 160 ||
            string.IsNullOrWhiteSpace(level.AssignedTo) || level.AssignedTo.Length > 200 ||
            (level.DueHours is not null && level.DueHours is < 1 or > 2160) ||
            (level.EscalationHours is not null && level.EscalationHours is < 1 or > 2160) ||
            ((level.EscalationHours is null) != string.IsNullOrWhiteSpace(level.EscalateTo)) ||
            (level.DueHours is not null && level.EscalationHours is not null && level.EscalationHours >= level.DueHours) ||
            (level.EscalateTo?.Length ?? 0) > 200 || level.Mode is not ("all" or "any")) return false;
        var assignees = level.AssignedTo.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return assignees.Length is > 0 and <= 20 && assignees.Distinct(StringComparer.OrdinalIgnoreCase).Count() == assignees.Length;
    }

    private Node? Next(Node node, string output)
    {
        var edge = _edges.SingleOrDefault(x => EndpointNode(x.Source, _nodes) == node.Id && Output(node, x.Source) == output);
        return edge is null ? null : _nodes[EndpointNode(edge.Target, _nodes)];
    }

    private static void ApplyConnectorResponseMappings(Node node, ExecutionState state, string responseJson)
    {
        JsonDocument response;
        try { response = JsonDocument.Parse(responseJson); }
        catch (JsonException exception)
        {
            throw new InvalidOperationException($"Integration node '{node.Title}' returned a non-JSON response, but response mappings are configured.", exception);
        }
        using (response)
        {
            if (response.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Integration node '{node.Title}' must return a JSON object for response mapping.");
            foreach (var mapping in ParseConnectorResponseMappings(node.Title, node.Settings))
            {
                var current = response.RootElement;
                foreach (var segment in mapping.Path.Split('.', StringSplitOptions.None))
                {
                    if (!TryGetPropertyIgnoreCase(current, segment, out var next))
                        throw new InvalidOperationException($"Integration node '{node.Title}' response is missing mapped path '{mapping.Path}'.");
                    current = next;
                }
                var raw = current.GetRawText();
                if (System.Text.Encoding.UTF8.GetByteCount(raw) > 16_384)
                    throw new InvalidOperationException($"Integration node '{node.Title}' mapped output '{mapping.Key}' exceeds 16 KB.");
                state.MappedOutputs[mapping.Key] = raw;
            }
            if (state.MappedOutputs.Sum(output => System.Text.Encoding.UTF8.GetByteCount(output.Key) +
                    System.Text.Encoding.UTF8.GetByteCount(output.Value)) > 65_536)
                throw new InvalidOperationException("The workflow's mapped integration outputs exceed the 64 KB execution-context limit.");
        }
    }

    private static bool Evaluate(Node node, JsonElement data, IReadOnlyDictionary<string, string>? mappedOutputs = null)
    {
        if (!node.Settings.TryGetValue("field", out var field) || !node.Settings.TryGetValue("operator", out var op))
            throw new InvalidOperationException($"Condition '{node.Title}' references a missing field or operator.");
        JsonDocument? mappedDocument = null;
        JsonElement actual;
        if (IsStepOutputKey(field))
        {
            if (mappedOutputs is null || !mappedOutputs.TryGetValue(field[6..], out var rawValue))
                throw new InvalidOperationException($"Condition '{node.Title}' references unavailable mapped output '{field}'.");
            mappedDocument = JsonDocument.Parse(rawValue);
            actual = mappedDocument.RootElement;
        }
        else if (!TryGetPropertyIgnoreCase(data, field, out actual))
            throw new InvalidOperationException($"Condition '{node.Title}' references a missing field or operator.");
        using (mappedDocument)
        {
        var expected = node.Settings.GetValueOrDefault("value") ?? string.Empty;
        var actualText = actual.ToString();
        var numericComparison = op is "==" or "!=" or ">" or ">=" or "<" or "<=" or "eq" or "neq" or "gt" or "gte" or "lt" or "lte";
        if (numericComparison && decimal.TryParse(actualText, NumberStyles.Number, CultureInfo.InvariantCulture, out var left) &&
            decimal.TryParse(expected, NumberStyles.Number, CultureInfo.InvariantCulture, out var right))
            return op switch { "==" or "eq" => left == right, "!=" or "neq" => left != right, ">" or "gt" => left > right, ">=" or "gte" => left >= right, "<" or "lt" => left < right, "<=" or "lte" => left <= right, _ => throw new InvalidOperationException($"Unsupported condition operator '{op}'.") };
        var comparison = string.Compare(actualText, expected, StringComparison.OrdinalIgnoreCase);
        return op switch { "==" or "eq" => comparison == 0, "!=" or "neq" => comparison != 0, "contains" => actualText.Contains(expected, StringComparison.OrdinalIgnoreCase), ">" or "gt" => comparison > 0, ">=" or "gte" => comparison >= 0, "<" or "lt" => comparison < 0, "<=" or "lte" => comparison <= 0, _ => throw new InvalidOperationException($"Unsupported condition operator '{op}'.") };
        }
    }

    private static void ValidateCondition(string title, IReadOnlyDictionary<string, string> settings)
    {
        if (!settings.TryGetValue("field", out var field) || string.IsNullOrWhiteSpace(field) || field.Length > 200)
            throw new ArgumentException($"Condition '{title}' requires a field name no longer than 200 characters.");
        if (!settings.TryGetValue("operator", out var operation) || operation is not
            ("==" or "!=" or ">" or ">=" or "<" or "<=" or "contains" or "eq" or "neq" or "gt" or "gte" or "lt" or "lte"))
            throw new ArgumentException($"Condition '{title}' uses an unsupported operator.");
        if (!settings.TryGetValue("value", out var value) || value.Length > 4000)
            throw new ArgumentException($"Condition '{title}' requires a comparison value no longer than 4000 characters.");
    }

    private static string EndpointNode(string endpoint, IReadOnlyDictionary<string, Node> nodes) =>
        nodes.Keys.Where(key => endpoint.StartsWith(key + "-", StringComparison.Ordinal)).OrderByDescending(key => key.Length).First();

    private List<Edge> Outgoing(Node node, string output) => _edges
        .Where(edge => EndpointNode(edge.Source, _nodes) == node.Id && Output(node, edge.Source) == output)
        .ToList();

    private TokenContext ReadTokenContext(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new([]);
        try { return JsonSerializer.Deserialize<TokenContext>(json) ?? new([]); }
        catch (JsonException exception) { throw new ArgumentException("Workflow branch context is malformed.", exception); }
    }

    private static string WriteTokenContext(TokenContext context) => JsonSerializer.Serialize(context);

    private static ExecutionState ReadExecutionState(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var state = JsonSerializer.Deserialize<ExecutionState>(json) ?? new();
            return new ExecutionState
            {
                JoinArrivals = state.JoinArrivals,
                MappedOutputs = new Dictionary<string, string>(state.MappedOutputs ?? new(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)
            };
        }
        catch (JsonException exception) { throw new ArgumentException("Workflow join state is malformed.", exception); }
    }

    private static string WriteExecutionState(ExecutionState state) => JsonSerializer.Serialize(state);

    private static void ValidateParallelPairs(IReadOnlyDictionary<string, Node> nodes, IReadOnlyList<Edge> edges)
    {
        var forks = nodes.Values.Where(node => node.Type == "parallel-fork").ToArray();
        var joins = nodes.Values.Where(node => node.Type == "parallel-join").ToArray();
        if (forks.Length != joins.Length)
            throw new ArgumentException("Every parallel fork must have exactly one matching parallel join.");

        foreach (var fork in forks)
        {
            var pairedJoins = joins.Where(join => string.Equals(join.Settings.GetValueOrDefault("forkId"), fork.Id, StringComparison.Ordinal)).ToArray();
            if (pairedJoins.Length != 1)
                throw new ArgumentException($"Parallel fork '{fork.Title}' must be paired with exactly one join using its node id.");
            var join = pairedJoins[0];
            var branches = edges.Where(edge => EndpointNode(edge.Source, nodes) == fork.Id).ToArray();
            var branchNodeSets = new List<HashSet<string>>();

            bool EveryPathReachesJoin(string nodeId, HashSet<string> path)
            {
                if (nodeId == join.Id) return true;
                if (!path.Add(nodeId) || nodes[nodeId].Type == "end") return false;
                var nextEdges = edges.Where(edge => EndpointNode(edge.Source, nodes) == nodeId).ToArray();
                var valid = nextEdges.Length > 0 && nextEdges.All(edge =>
                    EveryPathReachesJoin(EndpointNode(edge.Target, nodes), new(path, StringComparer.Ordinal)));
                path.Remove(nodeId);
                return valid;
            }

            HashSet<string> NodesBeforeJoin(string nodeId, HashSet<string> visited)
            {
                if (nodeId == join.Id || !visited.Add(nodeId)) return visited;
                foreach (var edge in edges.Where(edge => EndpointNode(edge.Source, nodes) == nodeId))
                    NodesBeforeJoin(EndpointNode(edge.Target, nodes), visited);
                return visited;
            }

            for (var branchIndex = 0; branchIndex < branches.Length; branchIndex++)
            {
                var branch = branches[branchIndex];
                var branchStart = EndpointNode(branch.Target, nodes);
                if (!EveryPathReachesJoin(branchStart, new(StringComparer.Ordinal)))
                    throw new ArgumentException($"Every path from parallel fork '{fork.Title}' must pass through its matching join '{join.Title}'.");
                var branchNodes = NodesBeforeJoin(branchStart, new(StringComparer.Ordinal));
                var unexpectedEntry = edges.Any(edge =>
                {
                    var targetId = EndpointNode(edge.Target, nodes);
                    if (!branchNodes.Contains(targetId)) return false;
                    var sourceId = EndpointNode(edge.Source, nodes);
                    return !branchNodes.Contains(sourceId) &&
                        !(sourceId == fork.Id && edge.Id == branch.Id && targetId == branchStart);
                });
                if (unexpectedEntry)
                    throw new ArgumentException($"Parallel branch '{branch.Id}' from fork '{fork.Title}' has an incoming connection from outside that branch.");
                branchNodeSets.Add(branchNodes);
            }

            for (var left = 0; left < branchNodeSets.Count; left++)
            for (var right = left + 1; right < branchNodeSets.Count; right++)
                if (branchNodeSets[left].Overlaps(branchNodeSets[right]))
                    throw new ArgumentException($"Branches from parallel fork '{fork.Title}' must remain separate until join '{join.Title}'.");

            var allBranchNodes = branchNodeSets.SelectMany(set => set).ToHashSet(StringComparer.Ordinal);
            allBranchNodes.Add(fork.Id);
            var incoming = edges.Where(edge => EndpointNode(edge.Target, nodes) == join.Id).ToArray();
            if (incoming.Length < branches.Length || incoming.Any(edge => !allBranchNodes.Contains(EndpointNode(edge.Source, nodes))))
                throw new ArgumentException($"Parallel join '{join.Title}' must receive every branch from fork '{fork.Title}' and no outside branch.");
        }

        if (joins.Any(join => !nodes.TryGetValue(join.Settings.GetValueOrDefault("forkId") ?? string.Empty, out var fork) || fork.Type != "parallel-fork"))
            throw new ArgumentException("Every parallel join must reference an existing parallel fork.");
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement value, string name, out JsonElement property)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var candidate in value.EnumerateObject())
            {
                if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    property = candidate.Value;
                    return true;
                }
            }
        }
        property = default;
        return false;
    }
    private static string Output(Node node, string endpoint)
    {
        var port = endpoint.Length > node.Id.Length ? endpoint[(node.Id.Length + 1)..] : string.Empty;
        return node.Type switch
        {
            "condition" when port == "yes" => "yes",
            "condition" when port == "no" => "no",
            "approval" when port == "rejected" => "rejected",
            "approval" when port == "returned" => "returned",
            "approval" when port == "approved" => "approved",
            _ => "out"
        };
    }

    private static string? String(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed record Node(string Id, string Type, string Title, Dictionary<string, string> Settings);
    private sealed record Edge(string Id, string Source, string Target, string? Label);
}
