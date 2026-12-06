using System.Text.Json;
using UppaFederation.Execution.Contracts;

namespace UppaFederation.Rules;

public sealed class RuleEvaluator
{
    public const int MaximumNodes = 256;
    public const int MaximumDepth = 16;
    private static readonly HashSet<string> Operators = ["eq", "ne", "gt", "gte", "lt", "lte", "and", "or", "not", "add", "subtract", "contains"];

    public RuleErrorV1? Validate(RuleRequestV1 request)
    {
        try
        {
            if (request.SchemaVersion != 1) Fail("", "rule.version", "Unsupported rule contract version.");
            if (request.Record.ValueKind != JsonValueKind.Object || request.Input.ValueKind != JsonValueKind.Object) Fail("", "rule.context", "Record and input must be objects.");
            var nodes = 0; ValidateNode(request.Expression, "", 0, ref nodes); return null;
        }
        catch (RuleFailure failure) { return failure.Error; }
    }

    public RuleResultV1 Evaluate(RuleRequestV1 request, Guid userId, Guid? tenantId, CancellationToken ct = default)
    {
        if (Validate(request) is { } error) return new(false, null, error);
        try
        {
            var value = EvaluateNode(request.Expression, new(request.Record, request.Input, userId, tenantId), "", ct);
            return new(true, JsonSerializer.SerializeToElement(value), null);
        }
        catch (RuleFailure failure) { return new(false, null, failure.Error); }
        catch (OverflowException) { return new(false, null, new("", "rule.number", "Numeric result is out of range.")); }
    }

    private static void ValidateNode(JsonElement node, string path, int depth, ref int nodes)
    {
        if (depth > MaximumDepth || ++nodes > MaximumNodes) Fail(path, "rule.limit", "Rule exceeds its depth or node budget.");
        if (node.ValueKind != JsonValueKind.Object) Fail(path, "rule.shape", "Expression must be an object.");
        var names = node.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Distinct().Count() != names.Length) Fail(path, "rule.shape", "Duplicate expression properties are not allowed.");
        if (node.TryGetProperty("literal", out var literal))
        {
            if (names.Length != 1 || literal.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Undefined) Fail(path, "rule.literal", "Literal must be a scalar.");
            return;
        }
        if (node.TryGetProperty("scope", out var scope))
        {
            if (names.Length != 2 || scope.ValueKind != JsonValueKind.String || scope.GetString() is not ("record" or "input" or "user") ||
                !node.TryGetProperty("path", out var property) || property.ValueKind != JsonValueKind.String || !ValidPath(property.GetString()!)) Fail(path, "rule.reference", "Invalid scoped reference.");
            return;
        }
        if (names.Length != 2 || !node.TryGetProperty("operator", out var op) || op.ValueKind != JsonValueKind.String || !Operators.Contains(op.GetString()!) ||
            !node.TryGetProperty("arguments", out var args) || args.ValueKind != JsonValueKind.Array) Fail(path, "rule.operator", "Unknown operator or invalid arguments.");
        var operation = node.GetProperty("operator").GetString(); var arguments = node.GetProperty("arguments"); var count = arguments.GetArrayLength();
        if (operation == "not" ? count != 1 : operation is "and" or "or" ? count is < 2 or > 16 : count != 2) Fail(path, "rule.arity", "Invalid operator argument count.");
        var i = 0; foreach (var arg in arguments.EnumerateArray()) ValidateNode(arg, $"{path}/arguments/{i++}", depth + 1, ref nodes);
    }

    public static bool ValidPath(string path) => path.Length is > 0 and <= 200 && path.Split('.').Length <= 8 && path.Split('.').All(p =>
        p.Length > 0 && char.IsAsciiLetter(p[0]) && p.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && p is not ("constructor" or "prototype"));

    private static object? EvaluateNode(JsonElement node, RuleContextV1 context, string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (node.TryGetProperty("literal", out var literal)) return Scalar(literal, path);
        if (node.TryGetProperty("scope", out var scope))
        {
            var reference = node.GetProperty("path").GetString()!;
            if (scope.GetString() == "user")
                return reference
                    switch
                {
                    "id" => context.UserId.ToString(),
                    "tenantId" => context.TenantId?.ToString(),
                    _ => throw new RuleFailure(new(path, "rule.reference", "Unknown user property."))
                };

            var value = scope.GetString() == "record" ? context.Record : context.Input;

            foreach (var segment in reference.Split('.'))
                if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(segment, out value)) Fail(path, "rule.reference", "Referenced value is missing.");

            return Scalar(value, path);
        }

        var op = node.GetProperty("operator").GetString()!; var args = node.GetProperty("arguments").EnumerateArray().ToArray();

        object? Arg(int i) => EvaluateNode(args[i], context, $"{path}/arguments/{i}", ct);

        if (op == "and") return Enumerable.Range(0, args.Length).All(i => Boolean(Arg(i), path));

        if (op == "or") return Enumerable.Range(0, args.Length).Any(i => Boolean(Arg(i), path));

        if (op == "not") return !Boolean(Arg(0), path);

        var left = Arg(0); var right = Arg(1);
        return op switch
        {
            "eq" => Equals(left, right),
            "ne" => !Equals(left, right),
            "add" => Number(left, path) + Number(right, path),
            "subtract" => Number(left, path) - Number(right, path),
            "gt" => Number(left, path) > Number(right, path),
            "gte" => Number(left, path) >= Number(right, path),
            "lt" => Number(left, path) < Number(right, path),
            "lte" => Number(left, path) <= Number(right, path),
            "contains" when left is string text && right is string part => text.Contains(part, StringComparison.Ordinal),
            _ => throw new RuleFailure(new(path, "rule.type", "Operator operands have incompatible types."))
        };
    }

    private static object? Scalar(JsonElement value, string path) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
        _ => throw new RuleFailure(new(path, "rule.scalar", "Expected a supported scalar value."))
    };

    private static bool Boolean(object? value, string path) => value is bool boolean ? boolean : throw new RuleFailure(new(path, "rule.type", "Expected a boolean value."));

    private static decimal Number(object? value, string path) => value is decimal number ? number : throw new RuleFailure(new(path, "rule.type", "Expected a numeric value."));

    private static void Fail(string path, string code, string message) => throw new RuleFailure(new(path, code, message));

    private sealed class RuleFailure(RuleErrorV1 error) : Exception(error.Message) { public RuleErrorV1 Error { get; } = error; }

}
