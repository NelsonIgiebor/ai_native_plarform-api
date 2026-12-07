using System.Text.Json;

namespace UppaFederation.BusinessVocabulary.Contracts;

/// <summary>A published or draft system-wide business vocabulary release.</summary>
public sealed record BusinessVocabularyDocument(
    int Version,
    IReadOnlyList<BusinessConceptDefinition> Concepts);

/// <summary>
/// Tenant-specific changes are stored separately from the shared release. Matching keys replace
/// a shared concept; new keys add tenant-only concepts.
/// </summary>
public sealed record TenantBusinessVocabularyDocument(
    int BaseVersion,
    int Version,
    IReadOnlyList<BusinessConceptDefinition> Concepts);

public sealed record EffectiveBusinessVocabulary(
    int SystemVersion,
    int? TenantVersion,
    IReadOnlyList<BusinessConceptDefinition> Concepts);

public sealed record BusinessConceptDefinition(
    string Key,
    string Name,
    string Description,
    string? BusinessArea,
    IReadOnlyList<string> Synonyms,
    IReadOnlyList<string> ExampleQuestions,
    IReadOnlyList<BusinessFieldReference> Fields,
    BusinessRuleExpression? Rule = null,
    BusinessValueExpression? Calculation = null);

/// <summary>References a field in the provider-neutral canonical model.</summary>
public sealed record BusinessFieldReference(string EntityKey, string FieldKey);

/// <summary>
/// A constrained predicate tree. Supported kinds are all, any, not, compare, and truthy.
/// Compare operators are validated by <see cref="Validation.BusinessVocabularyValidator"/>.
/// </summary>
public sealed record BusinessRuleExpression(
    string Kind,
    BusinessFieldReference? Field = null,
    string? Operator = null,
    JsonElement? Value = null,
    BusinessFieldReference? CompareToField = null,
    IReadOnlyList<BusinessRuleExpression>? Children = null);

/// <summary>A constrained scalar expression for a derived business measure.</summary>
public sealed record BusinessValueExpression(
    string Kind,
    BusinessFieldReference? Field = null,
    JsonElement? Value = null,
    IReadOnlyList<BusinessValueExpression>? Arguments = null);

public sealed record CanonicalBusinessField(
    BusinessFieldReference Reference,
    string DataType);

public sealed record BusinessVocabularyValidationResult(IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}
