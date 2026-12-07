using UppaFederation.BusinessVocabulary.Contracts;
using UppaFederation.BusinessVocabulary.Validation;
using UppaFederation.BusinessVocabulary.Resolution;
using UppaFederation.BusinessVocabulary.AI;
using UppaFederation.Integrations.Contracts;
using System.Text.Json;

namespace UppaFederation.Builders.Services;

public sealed class BusinessVocabularyStore(BuilderDbContext db)
{
    public async Task<string> SelectAuthorizedPromptContextAsync(Guid tenantId, string question,
        IReadOnlyDictionary<string, HashSet<string>> authorizedEntityFields, CancellationToken token)
    {
        var vocabulary = await GetEffectiveAsync(tenantId, token);
        var canonical = await CanonicalModelCatalogStore.GetActiveAsync(db, token);
        var known = canonical.Entities.SelectMany(entity => entity.Fields.Select(field =>
            $"{entity.Key}.{field.Key}")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var safeConcepts = vocabulary.Concepts.Where(concept => concept.Fields.Count > 0 && concept.Fields.All(reference =>
            known.Contains($"{reference.EntityKey}.{reference.FieldKey}") &&
            authorizedEntityFields.TryGetValue(reference.EntityKey, out var fields) && fields.Contains(reference.FieldKey)))
            .ToArray();
        return BusinessVocabularyContextSelector.Select(vocabulary with { Concepts = safeConcepts }, question).ConceptsJson;
    }

    public async Task<BusinessVocabularyDocument> GetActiveSystemAsync(CancellationToken token)
    {
        var release = await db.BusinessVocabularyVersions.AsNoTracking().Where(x => x.Status == "Published")
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        return release is null
            ? new BusinessVocabularyDocument(1, [])
            : BusinessVocabularyValidator.ParseAndValidate(release.VocabularyJson);
    }

    public async Task<EffectiveBusinessVocabulary> GetEffectiveAsync(Guid tenantId, CancellationToken token)
    {
        var system = await GetActiveSystemAsync(token);
        var overlay = await db.TenantBusinessVocabularyVersions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Status == "Published")
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        if (overlay is null)
            return new(system.Version, null, system.Concepts);
        var tenant = JsonSerializer.Deserialize<TenantBusinessVocabularyDocument>(overlay.VocabularyJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true });
        if (tenant is null || overlay.BaseSystemVersion != system.Version || tenant.BaseVersion != system.Version)
            return new(system.Version, overlay.Version, system.Concepts);
        return BusinessVocabularyComposer.Compose(system, tenant);
    }
}
