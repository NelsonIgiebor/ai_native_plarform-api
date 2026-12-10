using UppaFederation.BusinessVocabulary.Contracts;

namespace UppaFederation.BusinessVocabulary.Resolution;

public static class BusinessVocabularyComposer
{
    /// <summary>
    /// Composes the effective business vocabulary from the shared vocabulary and an optional tenant vocabulary.
    /// </summary>
    /// <remarks>Concept keys are matched case-insensitively.</remarks>
    /// <param name="shared">The shared business vocabulary.</param>
    /// <param name="tenant">The tenant business vocabulary, or null to use only the shared vocabulary.</param>
    /// <returns>The effective business vocabulary with tenant concepts overriding shared concepts.</returns>
    /// <exception cref="InvalidOperationException">The tenant business vocabulary is not based on the active shared vocabulary version.</exception>
    public static EffectiveBusinessVocabulary Compose(BusinessVocabularyDocument shared,
        TenantBusinessVocabularyDocument? tenant)
    {
        ArgumentNullException.ThrowIfNull(shared);
        var concepts = shared.Concepts.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        if (tenant is null) return new(shared.Version, null, Sort(concepts.Values));
        if (tenant.BaseVersion != shared.Version)
            throw new InvalidOperationException("The tenant vocabulary must be rebased to the active system vocabulary before it can be composed.");

        foreach (var concept in tenant.Concepts)
            concepts[concept.Key] = concept;

        return new(shared.Version, tenant.Version, Sort(concepts.Values));
    }

    private static IReadOnlyList<BusinessConceptDefinition> Sort(IEnumerable<BusinessConceptDefinition> concepts) =>
        concepts.OrderBy(x => x.BusinessArea, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
