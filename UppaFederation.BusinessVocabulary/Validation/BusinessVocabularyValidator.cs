using System.Text.Json;
using UppaFederation.BusinessVocabulary.Contracts;

namespace UppaFederation.BusinessVocabulary.Validation;

/// <summary>
/// Provides parsing and validation operations for shared and tenant business vocabularies.
/// </summary>
/// <remarks>Enforces document, concept, field, rule, calculation, size, depth, and expression
/// constraints.</remarks>
public static class BusinessVocabularyValidator
{
    private const int MaxDocumentBytes = 2_000_000;
    private const int MaxConcepts = 2_000;
    private const int MaxExpressionNodes = 256;
    private const int MaxExpressionDepth = 16;
    private static readonly HashSet<string> RuleKinds = new(StringComparer.OrdinalIgnoreCase)
        { "all", "any", "not", "compare", "truthy" };
    private static readonly HashSet<string> ComparisonOperators = new(StringComparer.OrdinalIgnoreCase)
        { "eq", "neq", "lt", "lte", "gt", "gte", "contains", "in", "notIn", "beforeToday", "afterToday",
          "fieldLt", "fieldLte", "fieldGt", "fieldGte", "isNull", "isNotNull" };
    private static readonly HashSet<string> ValueKinds = new(StringComparer.OrdinalIgnoreCase)
        { "field", "literal", "add", "subtract", "multiply", "divide", "negate", "min", "max" };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        { PropertyNameCaseInsensitive = true, MaxDepth = MaxExpressionDepth + 4 };

    /// <summary>
    /// Parses a JSON vocabulary document and validates it against the available business fields.
    /// </summary>
    /// <param name="json">The vocabulary JSON to parse and validate.</param>
    /// <param name="canonicalFields">The canonical business fields used to validate field references, or null to validate without them.</param>
    /// <returns>The parsed and validated business vocabulary document.</returns>
    /// <exception cref="ArgumentException">Vocabulary JSON is missing, exceeds 2 MB, is empty, or fails validation.</exception>
    public static BusinessVocabularyDocument ParseAndValidate(string json,
        IReadOnlyCollection<CanonicalBusinessField>? canonicalFields = null)
    {
        if (string.IsNullOrWhiteSpace(json) || System.Text.Encoding.UTF8.GetByteCount(json) > MaxDocumentBytes)
            throw new ArgumentException("Vocabulary JSON is required and must be at most 2 MB.", nameof(json));

        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxExpressionDepth + 4 });
        var document = JsonSerializer.Deserialize<BusinessVocabularyDocument>(parsed.RootElement.GetRawText(), JsonOptions)
            ?? throw new ArgumentException("Vocabulary JSON is empty.", nameof(json));
        var result = Validate(document, canonicalFields);
        if (!result.IsValid) throw new ArgumentException(string.Join(" ", result.Errors), nameof(json));
        return document;
    }

    /// <summary>
    /// Validates a business vocabulary document and reports all validation errors.
    /// </summary>
    /// <param name="document">The business vocabulary document to validate.</param>
    /// <param name="canonicalFields">The canonical fields that concept field references may be validated against.</param>
    /// <returns>A validation result containing the vocabulary document errors.</returns>
    public static BusinessVocabularyValidationResult Validate(BusinessVocabularyDocument? document,
        IReadOnlyCollection<CanonicalBusinessField>? canonicalFields = null)
    {
        var errors = new List<string>();
        if (document is null) return new(["A vocabulary document is required."]);
        if (document.Version < 1) errors.Add("Vocabulary version must be positive.");
        if (document.Concepts is null || document.Concepts.Count > MaxConcepts)
            return new(errors.Append($"A vocabulary can contain at most {MaxConcepts} concepts.").ToArray());

        var knownFields = canonicalFields?.ToDictionary(x => FieldKey(x.Reference), x => x, StringComparer.OrdinalIgnoreCase);
        var conceptKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var concept in document.Concepts)
        {
            if (concept is null) { errors.Add("Concept entries cannot be empty."); continue; }
            if (!ValidKey(concept.Key) || !conceptKeys.Add(concept.Key))
                errors.Add($"Concept key '{concept.Key}' is invalid or duplicated.");
            if (string.IsNullOrWhiteSpace(concept.Name) || concept.Name.Length > 160)
                errors.Add($"Concept '{concept.Key}' needs a name of at most 160 characters.");
            if (string.IsNullOrWhiteSpace(concept.Description) || concept.Description.Length > 2_000)
                errors.Add($"Concept '{concept.Key}' needs a description of at most 2,000 characters.");
            if (concept.BusinessArea?.Length > 120)
                errors.Add($"Business area for '{concept.Key}' exceeds 120 characters.");
            ValidateTextList(concept.Key, "synonyms", concept.Synonyms, 40, 120, errors);
            ValidateTextList(concept.Key, "example questions", concept.ExampleQuestions, 20, 500, errors);
            if (concept.Fields is null || concept.Fields.Count > 100)
            {
                errors.Add($"Concept '{concept.Key}' can reference at most 100 canonical fields.");
                continue;
            }

            var declaredFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in concept.Fields)
            {
                if (field is null || !ValidKey(field.EntityKey) || !ValidKey(field.FieldKey))
                {
                    errors.Add($"Concept '{concept.Key}' contains an invalid canonical field reference.");
                    continue;
                }
                if (!declaredFields.Add(FieldKey(field)))
                    errors.Add($"Concept '{concept.Key}' repeats canonical field '{field.EntityKey}.{field.FieldKey}'.");
                if (knownFields is not null && !knownFields.ContainsKey(FieldKey(field)))
                    errors.Add($"Concept '{concept.Key}' references unknown canonical field '{field.EntityKey}.{field.FieldKey}'.");
            }

            var expressionCount = 0;
            if (concept.Rule is not null)
                ValidateRule(concept.Key, concept.Rule, declaredFields, knownFields, 1, ref expressionCount, errors);
            if (concept.Calculation is not null)
                ValidateValue(concept.Key, concept.Calculation, declaredFields, knownFields, 1, ref expressionCount, errors);
        }

        return new(errors);
    }

    /// <summary>
    /// Validates a tenant business vocabulary against the active shared vocabulary and optional canonical fields.
    /// </summary>
    /// <remarks>Reports the tenant document as invalid when it is missing or is based on a different shared
    /// vocabulary version.</remarks>
    /// <param name="tenantDocument">The tenant business vocabulary document to validate.</param>
    /// <param name="sharedDocument">The active shared business vocabulary document.</param>
    /// <param name="canonicalFields">The canonical business fields used during validation.</param>
    /// <returns>The validation result containing distinct tenant vocabulary validation errors.</returns>
    public static BusinessVocabularyValidationResult Validate(TenantBusinessVocabularyDocument? tenantDocument,
        BusinessVocabularyDocument sharedDocument, IReadOnlyCollection<CanonicalBusinessField>? canonicalFields = null)
    {
        var errors = new List<string>();
        if (tenantDocument is null) return new(["A tenant vocabulary document is required."]);
        if (tenantDocument.BaseVersion != sharedDocument.Version)
            errors.Add($"Tenant vocabulary is based on system version {tenantDocument.BaseVersion}, but version {sharedDocument.Version} is active. Rebase it before saving.");
        var overlay = new BusinessVocabularyDocument(Math.Max(tenantDocument.Version, 1), tenantDocument.Concepts);
        errors.AddRange(Validate(overlay, canonicalFields).Errors);
        return new(errors.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// Validates a business rule expression and records validation errors.
    /// </summary>
    /// <remarks>Recursively validates nested expressions and limits traversal depth.</remarks>
    /// <param name="conceptKey">The key of the concept containing the rule.</param>
    /// <param name="expression">The business rule expression to validate.</param>
    /// <param name="declaredFields">The fields declared for the concept.</param>
    /// <param name="knownFields">The canonical fields available to the rule.</param>
    /// <param name="depth">The current nesting depth of the expression.</param>
    /// <param name="count">The number of expression nodes entered during validation.</param>
    /// <param name="errors">The list that receives validation errors.</param>
    private static void ValidateRule(string conceptKey, BusinessRuleExpression expression,
        HashSet<string> declaredFields, Dictionary<string, CanonicalBusinessField>? knownFields,
        int depth, ref int count, List<string> errors)
    {
        if (!EnterExpression(conceptKey, expression.Kind, depth, ref count, errors)) return;
        var children = expression.Children;
        switch (expression.Kind.ToLowerInvariant())
        {
            case "all":
            case "any":
                if (expression.Field is not null || expression.Operator is not null || expression.Value is not null ||
                    children is null || children.Count is < 1 or > 64)
                    errors.Add($"Rule '{conceptKey}' uses an invalid {expression.Kind} group.");
                else foreach (var child in children) ValidateRule(conceptKey, child, declaredFields, knownFields, depth + 1, ref count, errors);
                break;
            case "not":
                if (children is null || children.Count != 1 || expression.Field is not null || expression.Operator is not null)
                    errors.Add($"Rule '{conceptKey}' requires exactly one child for not.");
                else ValidateRule(conceptKey, children[0], declaredFields, knownFields, depth + 1, ref count, errors);
                break;
            case "truthy":
                if (!ValidReference(conceptKey, expression.Field, declaredFields, knownFields, errors) || children is { Count: > 0 } ||
                    expression.Value is not null || expression.Operator is not null)
                    errors.Add($"Rule '{conceptKey}' uses an invalid truthy expression.");
                break;
            case "compare":
                ValidateComparison(conceptKey, expression, declaredFields, knownFields, errors);
                break;
            default:
                errors.Add($"Rule kind '{expression.Kind}' is not supported in concept '{conceptKey}'.");
                break;
        }
    }
     
    /// <summary>
    /// Validates a business rule comparison expression and adds validation errors for unsupported operators or invalid
    /// field and value configurations.
    /// </summary>
    /// <remarks>Checks operator support, field references, comparison-value requirements, value shape, and
    /// value size.</remarks>
    /// <param name="conceptKey">The key of the concept containing the comparison.</param>
    /// <param name="expression">The business rule comparison expression to validate.</param>
    /// <param name="declaredFields">The fields declared for the concept.</param>
    /// <param name="knownFields">The canonical fields known in the concept's vocabulary.</param>
    /// <param name="errors">The collection that receives comparison validation errors.</param>
    private static void ValidateComparison(string conceptKey, BusinessRuleExpression expression,
        HashSet<string> declaredFields, Dictionary<string, CanonicalBusinessField>? knownFields, List<string> errors)
    {
        var op = expression.Operator;
        var validField = ValidReference(conceptKey, expression.Field, declaredFields, knownFields, errors);
        if (string.IsNullOrWhiteSpace(op) || !ComparisonOperators.Contains(op))
        {
            errors.Add($"Comparison operator '{op}' is not supported in concept '{conceptKey}'.");
            return;
        }
        if (!validField || expression.Children is { Count: > 0 }) return;

        var needsOtherField = op.StartsWith("field", StringComparison.OrdinalIgnoreCase);
        var needsToday = op.Equals("beforeToday", StringComparison.OrdinalIgnoreCase) || op.Equals("afterToday", StringComparison.OrdinalIgnoreCase);
        var needsNoValue = needsToday || op.Equals("isNull", StringComparison.OrdinalIgnoreCase) || op.Equals("isNotNull", StringComparison.OrdinalIgnoreCase);
        if (needsOtherField)
        {
            if (expression.CompareToField is null || expression.Value is not null)
                errors.Add($"Operator '{op}' in concept '{conceptKey}' requires compareToField and no literal value.");
            else _ = ValidReference(conceptKey, expression.CompareToField, declaredFields, knownFields, errors);
        }
        else if (needsNoValue)
        {
            if (expression.Value is not null || expression.CompareToField is not null)
                errors.Add($"Operator '{op}' in concept '{conceptKey}' does not take a comparison value.");
        }
        else if (expression.Value is null || expression.CompareToField is not null)
            errors.Add($"Operator '{op}' in concept '{conceptKey}' requires a literal value.");

        if (expression.Value is JsonElement value)
        {
            var isSetOperator = op.Equals("in", StringComparison.OrdinalIgnoreCase) || op.Equals("notIn", StringComparison.OrdinalIgnoreCase);
            if ((isSetOperator && value.ValueKind != JsonValueKind.Array) || (!isSetOperator && value.ValueKind is JsonValueKind.Array or JsonValueKind.Object))
                errors.Add($"Operator '{op}' has an invalid value shape in concept '{conceptKey}'.");
            if (value.GetRawText().Length > 4_000) errors.Add($"A comparison value in concept '{conceptKey}' is too large.");
        }
    }

    /// <summary>
    /// Validates a business value expression and records any validation errors.
    /// </summary>
    /// <param name="conceptKey">The key of the concept containing the expression.</param>
    /// <param name="expression">The business value expression to validate.</param>
    /// <param name="declaredFields">The set of fields declared within the concept.</param>
    /// <param name="knownFields">The canonical fields available as references.</param>
    /// <param name="depth">The nesting depth of the expression.</param>
    /// <param name="count">The expression entry count used to track recursion.</param>
    /// <param name="errors">The collection that receives validation errors.</param>
    private static void ValidateValue(string conceptKey, BusinessValueExpression expression,
        HashSet<string> declaredFields, Dictionary<string, CanonicalBusinessField>? knownFields,
        int depth, ref int count, List<string> errors)
    {
        if (!EnterExpression(conceptKey, expression.Kind, depth, ref count, errors, ValueKinds)) return;
        var args = expression.Arguments;
        switch (expression.Kind.ToLowerInvariant())
        {
            case "field":
                if (!ValidReference(conceptKey, expression.Field, declaredFields, knownFields, errors) ||
                    expression.Value is not null || args is { Count: > 0 })
                    errors.Add($"Field expression in concept '{conceptKey}' is invalid.");
                break;
            case "literal":
                if (expression.Field is not null || expression.Value is null || args is { Count: > 0 } ||
                    expression.Value.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                    errors.Add($"Literal expression in concept '{conceptKey}' must contain one scalar value.");
                break;
            case "negate":
                ValidateArity(conceptKey, expression, 1, 1, errors);
                ValidateArguments(conceptKey, args, declaredFields, knownFields, depth, ref count, errors);
                break;
            case "add":
            case "subtract":
            case "multiply":
            case "divide":
                ValidateArity(conceptKey, expression, 2, 2, errors);
                ValidateArguments(conceptKey, args, declaredFields, knownFields, depth, ref count, errors);
                break;
            case "min":
            case "max":
                ValidateArity(conceptKey, expression, 2, 32, errors);
                ValidateArguments(conceptKey, args, declaredFields, knownFields, depth, ref count, errors);
                break;
        }
    }

    /// <summary>
    /// Validates business value expressions associated with a concept.
    /// </summary>
    /// <param name="conceptKey">The key identifying the business concept.</param>
    /// <param name="args">The argument expressions to validate.</param>
    /// <param name="declaredFields">The fields declared in the business vocabulary.</param>
    /// <param name="knownFields">The canonical fields available for validation.</param>
    /// <param name="depth">The nesting depth of the expressions.</param>
    /// <param name="count">The validation traversal count.</param>
    /// <param name="errors">The collection that receives validation errors.</param>
    private static void ValidateArguments(string conceptKey, IReadOnlyList<BusinessValueExpression>? args,
        HashSet<string> declaredFields, Dictionary<string, CanonicalBusinessField>? knownFields,
        int depth, ref int count, List<string> errors)
    {
        if (args is null) return;
        foreach (var arg in args) ValidateValue(conceptKey, arg, declaredFields, knownFields, depth + 1, ref count, errors);
    }

    /// <summary>
    /// Validates that a business value expression has the required argument arity and contains no field or literal
    /// value.
    /// </summary>
    /// <param name="conceptKey">The key of the concept containing the expression.</param>
    /// <param name="expression">The business value expression to validate.</param>
    /// <param name="minimum">The minimum number of arguments required.</param>
    /// <param name="maximum">The maximum number of arguments allowed.</param>
    /// <param name="errors">The collection that receives validation errors.</param>
    private static void ValidateArity(string conceptKey, BusinessValueExpression expression, int minimum, int maximum,
        List<string> errors)
    {
        if (expression.Arguments is null || expression.Arguments.Count < minimum || expression.Arguments.Count > maximum ||
            expression.Field is not null || expression.Value is not null)
            errors.Add($"Calculation '{expression.Kind}' in concept '{conceptKey}' needs {minimum}" +
                (minimum == maximum ? "" : $"–{maximum}") + " arguments and no field or literal value.");
    }

    /// <summary>
    /// Validates an expression against configured depth, node, kind, and support limits.
    /// </summary>
    /// <param name="conceptKey">The concept containing the expression.</param>
    /// <param name="kind">The expression kind to validate.</param>
    /// <param name="depth">The expression depth.</param>
    /// <param name="count">The cumulative expression node count; incremented before validation.</param>
    /// <param name="errors">The collection that receives a validation error when the expression is invalid.</param>
    /// <param name="supported">The optional set of supported expression kinds.</param>
    /// <returns><see langword="true"/> when the expression is valid; otherwise, <see langword="false"/>.</returns>
    private static bool EnterExpression(string conceptKey, string? kind, int depth, ref int count,
        List<string> errors, HashSet<string>? supported = null)
    {
        count++;
        if (depth > MaxExpressionDepth || count > MaxExpressionNodes)
        {
            errors.Add($"Expressions in concept '{conceptKey}' exceed the depth or node limit.");
            return false;
        }
        if (string.IsNullOrWhiteSpace(kind) || kind.Length > 24 || supported is not null && !supported.Contains(kind))
        {
            errors.Add($"Expression kind '{kind}' is not supported in concept '{conceptKey}'.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Validates a field reference used in a concept expression.
    /// </summary>
    /// <param name="conceptKey">The key of the concept containing the expression.</param>
    /// <param name="reference">The business field reference to validate.</param>
    /// <param name="declaredFields">The set of fields declared by the concept.</param>
    /// <param name="knownFields">The canonical business fields available for validation, or null when canonical fields are not required.</param>
    /// <param name="errors">The collection to which validation error messages are added.</param>
    /// <returns>true when the reference is valid; otherwise, false.</returns>
    private static bool ValidReference(string conceptKey, BusinessFieldReference? reference,
        HashSet<string> declaredFields, Dictionary<string, CanonicalBusinessField>? knownFields, List<string> errors)
    {
        if (reference is null || !ValidKey(reference.EntityKey) || !ValidKey(reference.FieldKey))
        {
            errors.Add($"Concept '{conceptKey}' has an invalid field reference in its expression.");
            return false;
        }
        var key = FieldKey(reference);
        if (!declaredFields.Contains(key))
        {
            errors.Add($"Concept '{conceptKey}' expression uses undeclared field '{reference.EntityKey}.{reference.FieldKey}'.");
            return false;
        }
        if (knownFields is not null && !knownFields.ContainsKey(key))
        {
            errors.Add($"Concept '{conceptKey}' expression references unknown canonical field '{reference.EntityKey}.{reference.FieldKey}'.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Validates the text list associated with a concept.
    /// </summary>
    /// <param name="conceptKey">The key identifying the concept.</param>
    /// <param name="label">The singular label used to describe each list entry.</param>
    /// <param name="values">The text list to validate.</param>
    /// <param name="maximumCount">The maximum number of entries allowed.</param>
    /// <param name="maximumLength">The maximum number of characters allowed in each entry.</param>
    /// <param name="errors">The collection that receives validation errors.</param>
    private static void ValidateTextList(string conceptKey, string label, IReadOnlyList<string>? values,
        int maximumCount, int maximumLength, List<string> errors)
    {
        if (values is null || values.Count > maximumCount)
        {
            errors.Add($"Concept '{conceptKey}' can contain at most {maximumCount} {label}.");
            return;
        }
        if (values.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > maximumLength))
            errors.Add($"Each {label} entry for '{conceptKey}' must contain 1–{maximumLength} characters.");
        if (values.Where(value => value is not null).Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Count)
            errors.Add($"Concept '{conceptKey}' contains duplicate {label}.");
    }

    /// <summary>
    /// Determines whether the specified value is a valid lowercase identifier key.
    /// </summary>
    /// <remarks>The value cannot contain leading or trailing whitespace and must be 100 characters or
    /// fewer.</remarks>
    /// <param name="value">The value to validate.</param>
    /// <returns><see langword="true"/> if the value starts with an ASCII lowercase letter and contains only ASCII lowercase
    /// letters, ASCII digits, or underscores; otherwise, <see langword="false"/>.</returns>
    private static bool ValidKey(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 100 &&
        char.IsAsciiLetterLower(value[0]) && value.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_');

    private static string FieldKey(BusinessFieldReference reference) => $"{reference.EntityKey}.{reference.FieldKey}";
}
