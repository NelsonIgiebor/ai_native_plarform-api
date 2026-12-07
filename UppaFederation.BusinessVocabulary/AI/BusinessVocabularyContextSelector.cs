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

    private static BusinessVocabularyPromptContext Create(EffectiveBusinessVocabulary vocabulary,
        IReadOnlyList<BusinessConceptDefinition> concepts) => new(vocabulary.SystemVersion, vocabulary.TenantVersion,
        concepts, Serialize(vocabulary.SystemVersion, vocabulary.TenantVersion, concepts));

    private static string Serialize(int systemVersion, int? tenantVersion, IReadOnlyList<BusinessConceptDefinition> concepts) =>
        JsonSerializer.Serialize(new { systemVersion, tenantVersion, concepts }, JsonOptions);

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

    private static int PhraseScore(string query, string phrase, int weight) =>
        !string.IsNullOrWhiteSpace(phrase) && query.Contains(phrase, StringComparison.OrdinalIgnoreCase) ? weight : 0;

    private static int TokenOverlap(string text, HashSet<string> queryTokens) =>
        Tokens(text).Distinct(StringComparer.OrdinalIgnoreCase).Count(queryTokens.Contains);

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
