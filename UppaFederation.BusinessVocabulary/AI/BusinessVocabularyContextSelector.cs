using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UppaFederation.BusinessVocabulary.Contracts;

namespace UppaFederation.BusinessVocabulary.AI;

public sealed record BusinessVocabularyPromptContext(
    int SystemVersion,
    int? TenantVersion,
    IReadOnlyList<BusinessConceptDefinition> Concepts,
    string ConceptsJson);

/// <summary>Selects a small relevant vocabulary slice to ground an AI request.</summary>
public static partial class BusinessVocabularyContextSelector
{
    private const int DefaultMaxConcepts = 8;
    private const int DefaultMaxCharacters = 12_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "for", "from", "how", "in", "is", "it", "me", "my", "of", "on", "or", "our", "show", "the", "to", "what", "which", "with",
        "bir", "bu", "da", "de", "gibi", "hangi", "icin", "ile", "mi", "mı", "mu", "mü", "ne", "ve"
    };

    /// <summary>
    /// Selects vocabulary concepts relevant to a question within the configured limits.
    /// </summary>
    /// <param name="vocabulary">The effective business vocabulary to search.</param>
    /// <param name="question">The question used to rank and select relevant concepts.</param>
    /// <param name="maxConcepts">The maximum number of concepts to select. Clamped to a range of 1 through 32.</param>
    /// <param name="maxCharacters">The maximum serialized character count. Clamped to a range of 512 through 32,000.</param>
    /// <returns>A business vocabulary prompt context containing the selected concepts.</returns>
    public static BusinessVocabularyPromptContext Select(EffectiveBusinessVocabulary vocabulary, string question,
        int maxConcepts = DefaultMaxConcepts, int maxCharacters = DefaultMaxCharacters)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        maxConcepts = Math.Clamp(maxConcepts, 1, 32);
        maxCharacters = Math.Clamp(maxCharacters, 512, 32_000);
        var normalizedQuestion = question ?? string.Empty;
        var queryTokens = Tokens(normalizedQuestion).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (queryTokens.Count == 0)
            return Create(vocabulary, []);

        var ranked = vocabulary.Concepts
            .Select(concept => (Concept: concept, Score: Score(concept, normalizedQuestion, queryTokens)))
            .Where(candidate => candidate.Score > 0)
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Concept.Key, StringComparer.OrdinalIgnoreCase)
            .Take(maxConcepts)
            .ToArray();

        var selected = new List<BusinessConceptDefinition>();
        foreach (var candidate in ranked)
        {
            selected.Add(candidate.Concept);
            if (Serialize(vocabulary.SystemVersion, vocabulary.TenantVersion, selected).Length <= maxCharacters) continue;
            selected.RemoveAt(selected.Count - 1);
        }
        return Create(vocabulary, selected);
    }

    /// <summary>
    /// Creates a business vocabulary prompt context with serialized concept definitions.
    /// </summary>
    /// <param name="vocabulary">The effective business vocabulary containing the system and tenant versions.</param>
    /// <param name="concepts">The business concept definitions to include in the context.</param>
    /// <returns>A business vocabulary prompt context containing the versions, concepts, and serialized context.</returns>
    private static BusinessVocabularyPromptContext Create(EffectiveBusinessVocabulary vocabulary,
        IReadOnlyList<BusinessConceptDefinition> concepts) => new(vocabulary.SystemVersion, vocabulary.TenantVersion,
        concepts, Serialize(vocabulary.SystemVersion, vocabulary.TenantVersion, concepts));

    /// <summary>
    /// Serializes the system version, optional tenant version, and business concept definitions to JSON.
    /// </summary>
    /// <param name="systemVersion">The system version to include in the serialized result.</param>
    /// <param name="tenantVersion">The optional tenant version to include in the serialized result.</param>
    /// <param name="concepts">The business concept definitions to include in the serialized result.</param>
    /// <returns>A JSON string containing the system version, tenant version, and business concepts.</returns>
    private static string Serialize(int systemVersion, int? tenantVersion, IReadOnlyList<BusinessConceptDefinition> concepts) =>
        JsonSerializer.Serialize(new { systemVersion, tenantVersion, concepts }, JsonOptions);

    /// <summary>
    /// Calculates a relevance score for a business concept against a question.
    /// </summary>
    /// <remarks>Combines phrase matches and token overlap across the concept's name, key, synonyms, examples,
    /// business area, description, and fields.</remarks>
    /// <param name="concept">The business concept to score.</param>
    /// <param name="question">The question used to evaluate relevance.</param>
    /// <param name="queryTokens">The normalized tokens extracted from the question.</param>
    /// <returns>The relevance score assigned to the concept.</returns>
    private static int Score(BusinessConceptDefinition concept, string question, HashSet<string> queryTokens)
    {
        var score = 0;
        score += PhraseScore(question, concept.Name, 12);
        score += PhraseScore(question, concept.Key.Replace('_', ' '), 10);
        score += (concept.Synonyms ?? []).Sum(synonym => PhraseScore(question, synonym, 10));
        score += (concept.ExampleQuestions ?? []).Sum(example => PhraseScore(question, example, 5));

        score += TokenOverlap(concept.Name, queryTokens) * 5;
        score += TokenOverlap(concept.Key.Replace('_', ' '), queryTokens) * 4;
        score += (concept.Synonyms ?? []).Sum(synonym => TokenOverlap(synonym, queryTokens) * 4);
        score += TokenOverlap(concept.BusinessArea ?? string.Empty, queryTokens) * 2;
        score += TokenOverlap(concept.Description, queryTokens);
        score += (concept.Fields ?? []).Sum(field => TokenOverlap($"{field.EntityKey} {field.FieldKey}", queryTokens));
        return score;
    }

    /// <summary>
    /// Scores a query by the presence of a phrase.
    /// </summary>
    /// <param name="query">The query to search.</param>
    /// <param name="phrase">The phrase to locate in the query.</param>
    /// <param name="weight">The score assigned when the phrase is found.</param>
    /// <returns>The specified weight when the phrase is found in the query; otherwise, zero.</returns>
    private static int PhraseScore(string query, string phrase, int weight) =>
        !string.IsNullOrWhiteSpace(phrase) && query.Contains(phrase, StringComparison.OrdinalIgnoreCase) ? weight : 0;

    /// <summary>
    /// Counts the distinct tokens in text that match a query token.
    /// </summary>
    /// <remarks>Token matching is performed using ordinal, case-insensitive comparison.</remarks>
    /// <param name="text">The text whose tokens are evaluated.</param>
    /// <param name="queryTokens">The set of tokens to match.</param>
    /// <returns>The number of distinct matching tokens.</returns>
    private static int TokenOverlap(string text, HashSet<string> queryTokens) =>
        Tokens(text).Distinct(StringComparer.OrdinalIgnoreCase).Count(queryTokens.Contains);

    /// <summary>
    /// Extracts normalized words from text while excluding stop words and short tokens.
    /// </summary>
    /// <remarks>Text is normalized using compatibility decomposition and lowercased invariantly before
    /// matching.</remarks>
    /// <param name="text">The text to normalize and tokenize.</param>
    /// <returns>An enumerable containing normalized word tokens of at least two characters.</returns>
    private static IEnumerable<string> Tokens(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        foreach (Match match in WordRegex().Matches(normalized))
        {
            var token = match.Value;
            if (token.Length >= 2 && !StopWords.Contains(token)) yield return token;
        }
    }

    [GeneratedRegex("[\\p{L}\\p{N}_]+", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();
}
