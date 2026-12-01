using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data.Enums;
using System.Globalization;
using System.Text.Json;

namespace SorteFederation.Builders.Services;

public sealed class RulesRuntimeService(AuditService audit, IHttpContextAccessor accessor)
{
    public static void ValidateDefinition(string rulesJson)
    {
        if (string.IsNullOrWhiteSpace(rulesJson) || rulesJson.Length > 1_000_000)
            throw new ArgumentException("A rule definition is required and must be no larger than 1 MB.");
        try
        {
            using var document = JsonDocument.Parse(rulesJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("A rule definition must be a JSON object.");
            if (root.TryGetProperty("objectId", out var objectId) &&
                (objectId.ValueKind != JsonValueKind.String || !Guid.TryParse(objectId.GetString(), out _)))
                throw new ArgumentException("Rule objectId must be a valid object identifier.");
            if (root.TryGetProperty("trigger", out var trigger) &&
                (trigger.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(trigger.GetString()) || trigger.GetString()!.Length > 160))
                throw new ArgumentException("Rule trigger must be a non-empty event name no longer than 160 characters.");
            var budget = 0;
            ValidateNode(root, "rule", 0, ref budget, isRoot: true);
            if (root.TryGetProperty("validations", out var validations))
            {
                if (validations.ValueKind != JsonValueKind.Array || validations.GetArrayLength() is < 1 or > 20)
                    throw new ArgumentException("Rule validations must contain between 1 and 20 validation entries.");
                if (!root.TryGetProperty("objectId", out _) || !root.TryGetProperty("trigger", out var validationTrigger) ||
                    validationTrigger.GetString() is not ("record.created" or "record.updated"))
                    throw new ArgumentException("Record validation rules must be bound to a data object and use record.created or record.updated.");
                var index = 0;
                foreach (var validation in validations.EnumerateArray())
                {
                    if (validation.ValueKind != JsonValueKind.Object ||
                        validation.EnumerateObject().Any(property => property.Name is not ("when" or "message")) ||
                        !validation.TryGetProperty("when", out var when) ||
                        !validation.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(message.GetString()) || message.GetString()!.Length > 1000)
                        throw new ArgumentException($"Rule validation {index + 1} requires a condition and a message of at most 1000 characters.");
                    ValidateNode(when, $"rule.validations[{index}].when", 1, ref budget);
                    index++;
                }
            }
            if (root.TryGetProperty("transitions", out var transitions))
            {
                if (transitions.ValueKind != JsonValueKind.Array || transitions.GetArrayLength() is < 1 or > 20)
                    throw new ArgumentException("Rule transitions must contain between 1 and 20 allowed transitions.");
                if (!root.TryGetProperty("objectId", out _) || !root.TryGetProperty("trigger", out var transitionTrigger) ||
                    transitionTrigger.GetString() != "record.updated")
                    throw new ArgumentException("Status transitions must be bound to a data object and use record.updated.");
                var index = 0;
                foreach (var transition in transitions.EnumerateArray())
                {
                    if (transition.ValueKind != JsonValueKind.Object ||
                        transition.EnumerateObject().Any(property => property.Name is not ("field" or "from" or "to" or "message")) ||
                        !transition.TryGetProperty("field", out var field) || field.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(field.GetString()) || field.GetString()!.Length > 200 ||
                        !transition.TryGetProperty("from", out var from) || from.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(from.GetString()) || from.GetString()!.Length > 200 ||
                        !transition.TryGetProperty("to", out var to) || to.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(to.GetString()) || to.GetString()!.Length > 200 ||
                        string.Equals(from.GetString(), to.GetString(), StringComparison.Ordinal) ||
                        !transition.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(message.GetString()) || message.GetString()!.Length > 1000)
                        throw new ArgumentException($"Rule transition {index + 1} requires a field, distinct from/to values, and a message.");
                    index++;
                }
            }
            if (root.TryGetProperty("aggregateValidations", out var aggregateValidations))
            {
                if (aggregateValidations.ValueKind != JsonValueKind.Array || aggregateValidations.GetArrayLength() is < 1 or > 20)
                    throw new ArgumentException("Rule aggregateValidations must contain between 1 and 20 entries.");
                if (!root.TryGetProperty("objectId", out _) || !root.TryGetProperty("trigger", out var aggregateTrigger) ||
                    aggregateTrigger.GetString() is not ("record.created" or "record.updated"))
                    throw new ArgumentException("Aggregate validations must be bound to a data object and use record.created or record.updated.");
                if (root.TryGetProperty("field", out _) || root.TryGetProperty("all", out _) || root.TryGetProperty("any", out _) ||
                    root.TryGetProperty("validations", out _) || root.TryGetProperty("transitions", out _) || root.TryGetProperty("actions", out _))
                    throw new ArgumentException("Aggregate budget rules are standalone rules and cannot include conditions, other validations, transitions, or actions.");
                var index = 0;
                foreach (var aggregate in aggregateValidations.EnumerateArray())
                {
                    if (aggregate.ValueKind != JsonValueKind.Object ||
                        aggregate.EnumerateObject().Any(property => property.Name is not ("field" or "groupBy" or "maximum" or "message")) ||
                        !aggregate.TryGetProperty("field", out var field) || field.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(field.GetString()) || field.GetString()!.Length > 200 ||
                        !aggregate.TryGetProperty("groupBy", out var groupBy) || groupBy.ValueKind != JsonValueKind.Array ||
                        groupBy.GetArrayLength() is < 1 or > 4 ||
                        groupBy.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String ||
                            string.IsNullOrWhiteSpace(item.GetString()) || item.GetString()!.Length > 200) ||
                        groupBy.EnumerateArray().Select(item => item.GetString()!).Distinct(StringComparer.Ordinal).Count() != groupBy.GetArrayLength() ||
                        !aggregate.TryGetProperty("maximum", out var maximum) || maximum.ValueKind != JsonValueKind.Number ||
                        !maximum.TryGetDecimal(out var maximumValue) || maximumValue < 0 ||
                        !aggregate.TryGetProperty("message", out var aggregateMessage) || aggregateMessage.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(aggregateMessage.GetString()) || aggregateMessage.GetString()!.Length > 1000)
                        throw new ArgumentException($"Rule aggregate validation {index + 1} requires a numeric field, one to four unique grouping fields, a non-negative maximum, and a message.");
                    index++;
                }
            }
            if (root.TryGetProperty("actions", out var actions))
            {
                if (actions.ValueKind != JsonValueKind.Array || actions.GetArrayLength() > 20)
                    throw new ArgumentException("Rule actions must be an array containing at most 20 actions.");
                foreach (var action in actions.EnumerateArray()) ValidateAction(action);
                if (root.TryGetProperty("trigger", out var actionTrigger) &&
                    string.Equals(actionTrigger.GetString(), "record.deleted", StringComparison.OrdinalIgnoreCase))
                {
                    var actionTypes = actions.EnumerateArray()
                        .Where(action => action.ValueKind == JsonValueKind.Object && action.TryGetProperty("type", out _))
                        .Select(action => action.GetProperty("type").GetString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (actionTypes.Contains("workflow.start"))
                        throw new ArgumentException("Rules triggered by record deletion cannot start a workflow because the source record no longer exists.");
                    if (actionTypes.Contains("record.field.set"))
                        throw new ArgumentException("Rules triggered by record deletion cannot set a field because their source record no longer exists.");
                }
            }
        }
        catch (JsonException ex) { throw new ArgumentException("Rule definition must be valid JSON.", ex); }
    }

    public static void ValidateFieldCompatibility(string rulesJson, IReadOnlyDictionary<string, BuilderFieldType> fields)
    {
        using var document = JsonDocument.Parse(rulesJson);
        ValidateConditionFields(document.RootElement, fields, "rule");
        if (document.RootElement.TryGetProperty("validations", out var validations))
        {
            var index = 0;
            foreach (var validation in validations.EnumerateArray())
            {
                ValidateConditionFields(validation.GetProperty("when"), fields, $"rule.validations[{index}].when");
                index++;
            }
        }
        if (document.RootElement.TryGetProperty("transitions", out var transitions))
        {
            foreach (var transition in transitions.EnumerateArray())
            {
                var fieldKey = transition.GetProperty("field").GetString()!;
                if (!fields.TryGetValue(fieldKey, out var fieldType) || fieldType is not (
                    BuilderFieldType.Text or BuilderFieldType.LongText or BuilderFieldType.Email or BuilderFieldType.Phone or
                    BuilderFieldType.Url or BuilderFieldType.SelectionBox or BuilderFieldType.RadioButton or BuilderFieldType.Choice))
                    throw new ArgumentException($"Rule transition field '{fieldKey}' must be a text or choice field on the selected data object.");
            }
        }
        if (document.RootElement.TryGetProperty("aggregateValidations", out var aggregateValidations))
        {
            foreach (var aggregate in aggregateValidations.EnumerateArray())
            {
                var fieldKey = aggregate.GetProperty("field").GetString()!;
                if (!fields.TryGetValue(fieldKey, out var fieldType) || fieldType is not (BuilderFieldType.Integer or BuilderFieldType.Decimal))
                    throw new ArgumentException($"Aggregate validation field '{fieldKey}' must be a numeric field on the selected data object.");
                foreach (var groupField in aggregate.GetProperty("groupBy").EnumerateArray())
                {
                    var groupKey = groupField.GetString()!;
                    if (!fields.TryGetValue(groupKey, out var groupType) || groupType is
                        BuilderFieldType.File or BuilderFieldType.UploadFile or BuilderFieldType.MultiChoice)
                        throw new ArgumentException($"Aggregate grouping field '{groupKey}' must be a scalar field on the selected data object.");
                }
            }
        }
    }

    public static IReadOnlyList<string> EvaluateValidationErrors(string rulesJson, string dataJson, string eventName,
        string? previousDataJson = null)
    {
        using var rules = JsonDocument.Parse(rulesJson);
        using var data = JsonDocument.Parse(dataJson);
        ValidateDefinition(rulesJson);
        if (data.RootElement.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Rule validation data must be a JSON object.");
        var root = rules.RootElement;
        if (!root.TryGetProperty("trigger", out var trigger) ||
            !string.Equals(trigger.GetString(), eventName, StringComparison.OrdinalIgnoreCase))
            return [];

        var conditionErrors = new List<string>();
        if (!Evaluate(root, data.RootElement, conditionErrors, "rule")) return [];
        var errors = new List<string>();
        if (root.TryGetProperty("validations", out var validations))
            foreach (var validation in validations.EnumerateArray())
                if (Evaluate(validation.GetProperty("when"), data.RootElement, conditionErrors, "rule.validation"))
                    errors.Add(validation.GetProperty("message").GetString()!);

        if (eventName.Equals("record.updated", StringComparison.OrdinalIgnoreCase) && previousDataJson is not null &&
            root.TryGetProperty("transitions", out var transitions))
        {
            using var previous = JsonDocument.Parse(previousDataJson);
            if (previous.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Previous record data for transition validation must be a JSON object.");
            foreach (var group in transitions.EnumerateArray().GroupBy(
                         item => item.GetProperty("field").GetString()!, StringComparer.OrdinalIgnoreCase))
            {
                var previousValue = ReadStringField(previous.RootElement, group.Key);
                var proposedValue = ReadStringField(data.RootElement, group.Key);
                if (string.Equals(previousValue, proposedValue, StringComparison.Ordinal)) continue;
                var allowed = group.Any(item =>
                    string.Equals(item.GetProperty("from").GetString(), previousValue, StringComparison.Ordinal) &&
                    string.Equals(item.GetProperty("to").GetString(), proposedValue, StringComparison.Ordinal));
                if (!allowed) errors.Add(group.First().GetProperty("message").GetString()!);
            }
        }
        return errors;
    }

    public static IReadOnlyList<AggregateRuleCheck> GetAggregateRuleChecks(string rulesJson, string dataJson, string eventName)
    {
        using var rules = JsonDocument.Parse(rulesJson);
        using var data = JsonDocument.Parse(dataJson);
        ValidateDefinition(rulesJson);
        if (data.RootElement.ValueKind != JsonValueKind.Object ||
            !rules.RootElement.TryGetProperty("trigger", out var trigger) ||
            !string.Equals(trigger.GetString(), eventName, StringComparison.OrdinalIgnoreCase) ||
            !rules.RootElement.TryGetProperty("aggregateValidations", out var aggregates)) return [];

        var checks = new List<AggregateRuleCheck>();
        foreach (var aggregate in aggregates.EnumerateArray())
        {
            var fieldKey = aggregate.GetProperty("field").GetString()!;
            if (!TryGetPropertyIgnoreCase(data.RootElement, fieldKey, out var amountNode) ||
                amountNode.ValueKind != JsonValueKind.Number || !amountNode.TryGetDecimal(out var amount))
            {
                checks.Add(new AggregateRuleCheck(fieldKey, new Dictionary<string, JsonElement>(), 0, 0, aggregate.GetProperty("message").GetString()!,
                    InvalidProposedValue: true));
                continue;
            }

            var groups = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var missingGroupValue = false;
            foreach (var groupField in aggregate.GetProperty("groupBy").EnumerateArray())
            {
                var groupKey = groupField.GetString()!;
                if (!TryGetPropertyIgnoreCase(data.RootElement, groupKey, out var groupValue) ||
                    groupValue.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
                    groupValue.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                {
                    missingGroupValue = true;
                    break;
                }
                groups[groupKey] = groupValue.Clone();
            }
            var maximum = aggregate.GetProperty("maximum").GetDecimal();
            checks.Add(new AggregateRuleCheck(fieldKey, groups, amount, maximum,
                aggregate.GetProperty("message").GetString()!, missingGroupValue));
        }
        return checks;
    }

    public sealed record AggregateRuleCheck(string FieldKey, IReadOnlyDictionary<string, JsonElement> GroupValues,
        decimal ProposedValue, decimal Maximum, string Message, bool MissingGroupValue = false,
        bool InvalidProposedValue = false);

    private static string? ReadStringField(JsonElement data, string fieldKey) =>
        TryGetPropertyIgnoreCase(data, fieldKey, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static void ValidateConditionFields(JsonElement node, IReadOnlyDictionary<string, BuilderFieldType> fields, string path)
    {
        if (node.ValueKind != JsonValueKind.Object) throw new ArgumentException($"{path} must be an object.");
        if (node.TryGetProperty("field", out var fieldNode))
        {
            var fieldKey = fieldNode.GetString() ?? string.Empty;
            if (!fields.TryGetValue(fieldKey, out var fieldType))
                throw new ArgumentException($"{path} references a field that does not belong to its selected data object.");
            var operation = node.GetProperty("operator").GetString()!.ToLowerInvariant();
            var isText = fieldType is BuilderFieldType.Text or BuilderFieldType.LongText or BuilderFieldType.Email or
                BuilderFieldType.Phone or BuilderFieldType.Url or BuilderFieldType.SelectionBox or
                BuilderFieldType.RadioButton or BuilderFieldType.Choice;
            var isOrdered = fieldType is BuilderFieldType.Integer or BuilderFieldType.Decimal or BuilderFieldType.Date or
                BuilderFieldType.DateTime or BuilderFieldType.Time;
            if ((operation is "contains" or "startswith" or "endswith") && !isText)
                throw new ArgumentException($"{path} uses '{operation}' with {fieldType}; text operators require a text field.");
            if ((operation is "gt" or "gte" or "lt" or "lte") && !isOrdered)
                throw new ArgumentException($"{path} uses '{operation}' with {fieldType}; ordered comparisons require a numeric or date/time field.");
            if (node.TryGetProperty("valueField", out var valueFieldNode))
            {
                var valueFieldKey = valueFieldNode.GetString() ?? string.Empty;
                if (!fields.TryGetValue(valueFieldKey, out var valueFieldType))
                    throw new ArgumentException($"{path} compares against a field that does not belong to its selected data object.");
                var valueIsText = valueFieldType is BuilderFieldType.Text or BuilderFieldType.LongText or BuilderFieldType.Email or
                    BuilderFieldType.Phone or BuilderFieldType.Url or BuilderFieldType.SelectionBox or
                    BuilderFieldType.RadioButton or BuilderFieldType.Choice;
                var valueIsOrdered = valueFieldType is BuilderFieldType.Integer or BuilderFieldType.Decimal or BuilderFieldType.Date or
                    BuilderFieldType.DateTime or BuilderFieldType.Time;
                var bothNumeric = (fieldType is BuilderFieldType.Integer or BuilderFieldType.Decimal) &&
                    (valueFieldType is BuilderFieldType.Integer or BuilderFieldType.Decimal);
                var bothBoolean = (fieldType is BuilderFieldType.Boolean or BuilderFieldType.Checkbox) &&
                    (valueFieldType is BuilderFieldType.Boolean or BuilderFieldType.Checkbox);
                var compatible = operation switch
                {
                    "contains" or "startswith" or "endswith" => isText && valueIsText,
                    "gt" or "gte" or "lt" or "lte" => isOrdered && valueIsOrdered && (bothNumeric || fieldType == valueFieldType),
                    "isnull" or "isnotnull" => true,
                    _ => fieldType == valueFieldType || bothNumeric || isText && valueIsText || bothBoolean
                };
                if (!compatible)
                    throw new ArgumentException($"{path} cannot compare {fieldType} field '{fieldKey}' with {valueFieldType} field '{valueFieldKey}' using '{operation}'.");
            }
            if (operation is not ("isnull" or "isnotnull") && node.TryGetProperty("value", out var valueNode))
                ValidateConditionValue(fieldType, valueNode, path);
            return;
        }
        foreach (var groupName in new[] { "all", "any" })
        {
            if (!node.TryGetProperty(groupName, out var group)) continue;
            var index = 0;
            foreach (var child in group.EnumerateArray())
                ValidateConditionFields(child, fields, $"{path}.{groupName}[{index++}]");
        }
    }

    private static void ValidateConditionValue(BuilderFieldType fieldType, JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Null) return;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
        var valid = fieldType switch
        {
            BuilderFieldType.Integer => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var integer) && decimal.Truncate(integer) == integer,
            BuilderFieldType.Decimal => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
            BuilderFieldType.Boolean or BuilderFieldType.Checkbox => bool.TryParse(text, out _),
            BuilderFieldType.Date => DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            BuilderFieldType.DateTime => DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out _),
            BuilderFieldType.Time => TimeOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            _ => true
        };
        if (!valid) throw new ArgumentException($"{path} comparison value is not valid for {fieldType}.");
    }

    private static void ValidateAction(JsonElement action)
    {
        if (action.ValueKind == JsonValueKind.String)
        {
            var type = action.GetString() ?? string.Empty;
            if (type is "event.audit" or "event.publish") return;
            throw new ArgumentException("String rule actions are limited to event.audit and event.publish. Notifications and workflow starts require an object with their parameters.");
        }
        if (action.ValueKind != JsonValueKind.Object || !action.TryGetProperty("type", out var typeNode) ||
            typeNode.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Each rule action must be an approved event string or an action object with a type.");

        var typeName = typeNode.GetString()?.ToLowerInvariant();
        var allowed = typeName switch
        {
            "notification.send" => new HashSet<string>(StringComparer.Ordinal) { "type", "recipientId", "recipientField", "title", "message", "notificationType", "actionUrl" },
            "workflow.start" => new HashSet<string>(StringComparer.Ordinal) { "type", "workflowId", "recordId" },
            "record.field.set" => new HashSet<string>(StringComparer.Ordinal) { "type", "field", "value" },
            _ => throw new ArgumentException("Rule action objects currently support notification.send, workflow.start, and record.field.set. Connector calls require the authenticated connector endpoint.")
        };
        if (action.EnumerateObject().Any(property => !allowed.Contains(property.Name)))
            throw new ArgumentException($"Action '{typeName}' contains an unsupported property.");

        if (typeName == "notification.send")
        {
            var hasRecipientId = action.TryGetProperty("recipientId", out _);
            var hasRecipientField = action.TryGetProperty("recipientField", out _);
            if (hasRecipientId == hasRecipientField)
                throw new ArgumentException("A notification action must specify exactly one of recipientId or recipientField.");
            if (hasRecipientId) RequireGuid(action, "recipientId");
            else RequireString(action, "recipientField", 200);
            RequireString(action, "title", 300);
            RequireString(action, "message", 4000);
            OptionalString(action, "notificationType", 80);
            OptionalString(action, "actionUrl", 2000);
        }
        else if (typeName == "workflow.start")
        {
            RequireGuid(action, "workflowId");
            if (action.TryGetProperty("recordId", out _)) RequireGuid(action, "recordId");
        }
        else
        {
            RequireString(action, "field", 200);
            if (!action.TryGetProperty("value", out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Array or JsonValueKind.Object)
                throw new ArgumentException("A record.field.set action requires a non-null primitive value.");
        }
    }

    public static void ValidateActionValue(BuilderFieldType fieldType, JsonElement value, string path)
    {
        if (fieldType is not (BuilderFieldType.Text or BuilderFieldType.LongText or BuilderFieldType.Integer or
            BuilderFieldType.Decimal or BuilderFieldType.Boolean or BuilderFieldType.Checkbox or BuilderFieldType.Date or
            BuilderFieldType.DateTime or BuilderFieldType.Time or BuilderFieldType.Email or BuilderFieldType.Phone or
            BuilderFieldType.Url or BuilderFieldType.SelectionBox or BuilderFieldType.RadioButton or BuilderFieldType.Choice))
            throw new ArgumentException($"{path} must target a writable primitive field; lookup, file, multi-choice, and user fields are not supported.");

        var compatible = fieldType switch
        {
            BuilderFieldType.Text or BuilderFieldType.LongText or BuilderFieldType.Email or BuilderFieldType.Phone or
                BuilderFieldType.Url or BuilderFieldType.SelectionBox or BuilderFieldType.RadioButton or BuilderFieldType.Choice
                => value.ValueKind == JsonValueKind.String,
            BuilderFieldType.Integer or BuilderFieldType.Decimal => value.ValueKind is JsonValueKind.Number or JsonValueKind.String,
            BuilderFieldType.Boolean or BuilderFieldType.Checkbox => value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.String,
            _ => value.ValueKind == JsonValueKind.String
        };
        if (!compatible) throw new ArgumentException($"{path} value is incompatible with {fieldType}.");
        ValidateConditionValue(fieldType, value, path);
    }

    private static void RequireString(JsonElement action, string name, int maxLength)
    {
        if (!action.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()) || value.GetString()!.Length > maxLength)
            throw new ArgumentException($"Rule action requires a non-empty '{name}' no longer than {maxLength} characters.");
    }

    private static void OptionalString(JsonElement action, string name, int maxLength)
    {
        if (action.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null &&
            (value.ValueKind != JsonValueKind.String || value.GetString()!.Length > maxLength))
            throw new ArgumentException($"Rule action '{name}' must be a string no longer than {maxLength} characters.");
    }

    private static void RequireGuid(JsonElement action, string name)
    {
        if (!action.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(value.GetString(), out _))
            throw new ArgumentException($"Rule action requires a valid '{name}'.");
    }

    private static void ValidateNode(JsonElement node, string path, int depth, ref int budget, bool isRoot = false)
    {
        if (depth > 16 || ++budget > 500)
            throw new ArgumentException("Rule conditions exceed the supported nesting or size limit.");
        if (node.ValueKind != JsonValueKind.Object)
            throw new ArgumentException($"{path} must be an object.");
        var allowedProperties = new HashSet<string>(StringComparer.Ordinal) { "all", "any", "field", "operator", "value", "valueField" };
        if (isRoot) { allowedProperties.Add("trigger"); allowedProperties.Add("actions"); allowedProperties.Add("objectId"); allowedProperties.Add("validations"); allowedProperties.Add("transitions"); allowedProperties.Add("aggregateValidations"); }
        if (node.EnumerateObject().Any(property => !allowedProperties.Contains(property.Name)))
            throw new ArgumentException($"{path} contains an unsupported property.");
        var hasAll = node.TryGetProperty("all", out var all);
        var hasAny = node.TryGetProperty("any", out var any);
        if (hasAll || hasAny)
        {
            if (hasAll && hasAny) throw new ArgumentException($"{path} cannot contain both all and any groups.");
            var group = hasAll ? all : any;
            if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() is < 1 or > 100)
                throw new ArgumentException($"{path} condition group must contain 1–100 conditions.");
            var index = 0;
            foreach (var child in group.EnumerateArray()) ValidateNode(child, $"{path}.{(hasAll ? "all" : "any")}[{index++}]", depth + 1, ref budget);
            return;
        }
        if (isRoot && node.TryGetProperty("aggregateValidations", out _)) return;
        if (!node.TryGetProperty("field", out var field) || field.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(field.GetString()) || field.GetString()!.Length > 200 ||
            !node.TryGetProperty("operator", out var op) || op.ValueKind != JsonValueKind.String)
            throw new ArgumentException($"{path} requires a field and operator.");
        var operatorName = op.GetString()!.ToLowerInvariant();
        if (operatorName is not ("eq" or "neq" or "contains" or "startswith" or "endswith" or "gt" or "gte" or "lt" or "lte" or "isnull" or "isnotnull"))
            throw new ArgumentException($"{path} uses unsupported operator '{operatorName}'.");
        var hasLiteral = node.TryGetProperty("value", out var value);
        var hasField = node.TryGetProperty("valueField", out var valueField);
        if (hasField && (valueField.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(valueField.GetString()) || valueField.GetString()!.Length > 200))
            throw new ArgumentException($"{path} valueField must be a non-empty field key no longer than 200 characters.");
        if (hasLiteral && hasField)
            throw new ArgumentException($"{path} must use either value or valueField, not both.");
        if (operatorName is "isnull" or "isnotnull")
        {
            if (hasLiteral || hasField) throw new ArgumentException($"{path} null checks cannot include value or valueField.");
        }
        else if (hasField)
        {
            if (operatorName is "contains" or "startswith" or "endswith")
                throw new ArgumentException($"{path} field-to-field comparisons do not support text containment operators.");
        }
        else if (!hasLiteral || value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array || value.ToString().Length > 4000)
            throw new ArgumentException($"{path} requires a scalar value or valueField for operator '{operatorName}'.");
    }

    public async Task<EvaluateRulesResponse> EvaluateAsync(EvaluateRulesRequest request, System.Security.Claims.ClaimsPrincipal user, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.RulesJson) || string.IsNullOrWhiteSpace(request.DataJson))
            throw new ArgumentException("RulesJson and DataJson are required.");
        try
        {
            using var rules = JsonDocument.Parse(request.RulesJson);
            using var data = JsonDocument.Parse(request.DataJson);
            ValidateDefinition(request.RulesJson);
            if (data.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Rule data must be a JSON object.");
            var errors = new List<string>();
            var matched = rules.RootElement.TryGetProperty("aggregateValidations", out _) ||
                Evaluate(rules.RootElement, data.RootElement, errors, "rule");
            var actions = matched && rules.RootElement.TryGetProperty("actions", out var actionNode) && actionNode.ValueKind == JsonValueKind.Array
                ? actionNode.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() :
                    x.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null)
                    .OfType<string>().Where(x => x.Length <= 160).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                : Array.Empty<string>();
            var eventName = rules.RootElement.TryGetProperty("trigger", out var trigger) && trigger.ValueKind == JsonValueKind.String
                ? trigger.GetString()! : string.Empty;
            var validationErrors = EvaluateValidationErrors(request.RulesJson, request.DataJson,
                eventName, request.PreviousDataJson).ToList();
            if (rules.RootElement.TryGetProperty("aggregateValidations", out _))
                validationErrors.AddRange(GetAggregateRuleChecks(request.RulesJson, request.DataJson, eventName)
                    .Where(check => check.InvalidProposedValue || check.MissingGroupValue)
                    .Select(check => check.Message));
            validationErrors = validationErrors.Distinct(StringComparer.Ordinal).ToList();
            var result = new EvaluateRulesResponse(matched, errors, actions, validationErrors);
            await audit.Record(new CreateAuditEventRequest(request.TenantId, "rules.evaluated", "rules", null,
                JsonSerializer.Serialize(new { matched, errorCount = errors.Count })), user, accessor.HttpContext?.TraceIdentifier, token);
            return result;
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"RulesJson or DataJson is invalid: {ex.Message}");
        }
    }

    private static bool Evaluate(JsonElement node, JsonElement data, List<string> errors, string path)
    {
        if (node.ValueKind != JsonValueKind.Object) { errors.Add($"{path} must be an object."); return false; }
        if (node.TryGetProperty("all", out var all))
            return all.EnumerateArray().Select((x, i) => Evaluate(x, data, errors, $"{path}.all[{i}]" )).All(x => x);
        if (node.TryGetProperty("any", out var any))
            return any.EnumerateArray().Select((x, i) => Evaluate(x, data, errors, $"{path}.any[{i}]" )).Any(x => x);
        if (!node.TryGetProperty("field", out var field) || !node.TryGetProperty("operator", out var op) || field.ValueKind != JsonValueKind.String || op.ValueKind != JsonValueKind.String)
        { errors.Add($"{path} requires field and operator."); return false; }
        var operatorName = op.GetString()!.ToLowerInvariant();
        var foundActual = TryGetPropertyIgnoreCase(data, field.GetString()!, out var actual);
        if (operatorName == "isnull") return !foundActual || actual.ValueKind == JsonValueKind.Null;
        if (operatorName == "isnotnull") return foundActual && actual.ValueKind != JsonValueKind.Null;
        if (!foundActual) return false;

        JsonElement expectedField = default;
        var compareFields = node.TryGetProperty("valueField", out var valueField);
        var hasExpectedField = !compareFields || TryGetPropertyIgnoreCase(data, valueField.GetString()!, out expectedField);
        if (!hasExpectedField) return false;
        if (compareFields)
        {
            var actualNull = actual.ValueKind == JsonValueKind.Null;
            var expectedNull = expectedField.ValueKind == JsonValueKind.Null;
            if (actualNull || expectedNull)
                return operatorName == "eq" ? actualNull && expectedNull : operatorName == "neq" && actualNull != expectedNull;
        }
        var expected = compareFields ? expectedField.ToString() : node.TryGetProperty("value", out var value) ? value.ToString() : null;
        var current = actual.ToString();
        return operatorName switch
        {
            "eq" => string.Equals(current, expected, StringComparison.OrdinalIgnoreCase),
            "neq" => !string.Equals(current, expected, StringComparison.OrdinalIgnoreCase),
            "contains" => current.Contains(expected ?? string.Empty, StringComparison.OrdinalIgnoreCase),
            "startswith" => current.StartsWith(expected ?? string.Empty, StringComparison.OrdinalIgnoreCase),
            "endswith" => current.EndsWith(expected ?? string.Empty, StringComparison.OrdinalIgnoreCase),
            "gt" => Compare(current, expected) > 0,
            "gte" => Compare(current, expected) >= 0,
            "lt" => Compare(current, expected) < 0,
            "lte" => Compare(current, expected) <= 0,
            "isnull" => actual.ValueKind == JsonValueKind.Null,
            "isnotnull" => actual.ValueKind != JsonValueKind.Null,
            _ => InvalidOperator(op.GetString()!, errors, path)
        };
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement value, string key, out JsonElement property)
    {
        if (value.ValueKind == JsonValueKind.Object)
            foreach (var item in value.EnumerateObject())
                if (string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase))
                {
                    property = item.Value;
                    return true;
                }
        property = default;
        return false;
    }

    private static int Compare(string current, string? expected)
    {
        if (expected is null) return string.Compare(current, null, StringComparison.OrdinalIgnoreCase);
        if (decimal.TryParse(current, NumberStyles.Number, CultureInfo.InvariantCulture, out var currentNumber) &&
            decimal.TryParse(expected, NumberStyles.Number, CultureInfo.InvariantCulture, out var expectedNumber))
            return currentNumber.CompareTo(expectedNumber);
        if (DateTimeOffset.TryParse(current, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var currentDateTime) &&
            DateTimeOffset.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var expectedDateTime))
            return currentDateTime.CompareTo(expectedDateTime);
        if (DateOnly.TryParse(current, CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentDate) &&
            DateOnly.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.None, out var expectedDate))
            return currentDate.CompareTo(expectedDate);
        if (TimeOnly.TryParse(current, CultureInfo.InvariantCulture, DateTimeStyles.None, out var currentTime) &&
            TimeOnly.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.None, out var expectedTime))
            return currentTime.CompareTo(expectedTime);
        return string.Compare(current, expected, StringComparison.OrdinalIgnoreCase);
    }
    private static bool InvalidOperator(string op, List<string> errors, string path) { errors.Add($"{path} uses unsupported operator '{op}'."); return false; }
}
