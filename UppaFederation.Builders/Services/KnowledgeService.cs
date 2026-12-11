 
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace UppaFederation.Builders.Services;

/// <summary>
/// Provides tenant-scoped knowledge document management, publishing, and vector search.
/// </summary>
/// <param name="factory">Creates tenant runtime database contexts.</param>
/// <param name="audit">Records knowledge document audit events.</param>
/// <param name="accessor">Provides access to the current HTTP context.</param>
public sealed class KnowledgeService(TenantRuntimeContextFactory factory, AuditService audit, IHttpContextAccessor accessor)
{
    /// <summary>
    /// Creates a knowledge document and its indexed chunks.
    /// </summary>
    /// <param name="request">The request containing the knowledge document details.</param>
    /// <param name="token">The cancellation token for the operation.</param>
    /// <returns>The created knowledge document.</returns>
    /// <exception cref="ArgumentException">The key or content is empty, or the document exceeds the supported size limits.</exception>
    public async Task<BuilderKnowledgeDocument> AddAsync(CreateKnowledgeDocumentRequest request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Key) || string.IsNullOrWhiteSpace(request.Content))
            throw new ArgumentException("Key and content are required.");
        if (request.Key.Trim().Length > 160 || request.Title.Trim().Length > 300 || request.Content.Length > 2_000_000 || request.Source?.Length > 500)
            throw new ArgumentException("Knowledge document exceeds the supported size limits.");
        var document = new BuilderKnowledgeDocument
        {
            TenantId = request.TenantId, Key = request.Key.Trim(), Title = request.Title.Trim(),
            Content = request.Content, Source = request.Source, MetadataJson = request.MetadataJson, ApplicationId = request.ApplicationId
        };
        await using var db = await factory.CreateAsync(request.TenantId, token);
        db.KnowledgeDocuments.Add(document);
        foreach (var (content, ordinal) in Chunk(document.Content, 1800).Select((content, ordinal) => (content, ordinal)))
        {
            db.KnowledgeChunks.Add(new BuilderKnowledgeChunk
            {
                TenantId = request.TenantId,
                DocumentId = document.Id,
                Ordinal = ordinal,
                Content = content,
                SourceUri = request.Source,
                IndexStatus = "pending"
            });
        }
        await db.SaveChangesAsync(token);
        await audit.Record(new CreateAuditEventRequest(request.TenantId, "knowledge.document.created", "knowledge-document", document.Id, null), accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal(), accessor.HttpContext?.TraceIdentifier, token);
        return document;
    }

    /// <summary>
    /// Splits a string into contiguous chunks of a specified maximum size.
    /// </summary>
    /// <remarks>The final chunk may contain fewer characters than size. Size must be greater than
    /// zero.</remarks>
    /// <param name="content">The string to split.</param>
    /// <param name="size">The maximum number of characters in each chunk.</param>
    /// <returns>A read-only list containing the resulting string chunks.</returns>
    private static IReadOnlyList<string> Chunk(string content, int size)
    {
        var chunks = new List<string>();
        for (var offset = 0; offset < content.Length; offset += size)
            chunks.Add(content.Substring(offset, Math.Min(size, content.Length - offset)));
        return chunks;
    }

    /// <summary>
    /// Searches published builder knowledge documents matching the supplied search terms.
    /// </summary>
    /// <remarks>Search terms match document titles or content and are combined with tenant and
    /// published-document filters.</remarks>
    /// <param name="request">The knowledge search criteria, including the tenant, query text, and result limit.</param>
    /// <param name="token">A cancellation token for the search operation.</param>
    /// <returns>A task whose result contains matching knowledge documents ordered by publish date.</returns>
    /// <exception cref="ArgumentException">Thrown when the query is empty or exceeds 500 characters.</exception>
    public async Task<List<BuilderKnowledgeDocument>> SearchAsync(KnowledgeSearchRequest request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > 500)
            throw new ArgumentException("Knowledge search text is required and must not exceed 500 characters.");
        var terms = request.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
        await using var db = await factory.CreateAsync(request.TenantId, token);
        var query = db.KnowledgeDocuments.AsNoTracking().Where(x => x.TenantId == request.TenantId && x.Published);
        foreach (var term in terms)
        {
            var value = term;
            query = query.Where(x => EF.Functions.ILike(x.Title, $"%{value}%") || EF.Functions.ILike(x.Content, $"%{value}%"));
        }
        return await query.OrderByDescending(x => x.PublishedAt).Take(Math.Clamp(request.Limit, 1, 50)).ToListAsync(token);
    }

    /// <summary>
    /// Searches the authorized tenant's indexed knowledge chunks using cosine distance.
    /// </summary>
    /// <param name="authorizedTenantId">The tenant whose knowledge chunks are searched.</param>
    /// <param name="embedding">The 1536-dimensional vector used to rank knowledge chunks.</param>
    /// <param name="limit">The maximum number of knowledge chunks to return, clamped between 1 and 50.</param>
    /// <param name="token">A cancellation token that can cancel the search.</param>
    /// <returns>The indexed knowledge chunks most similar to the embedding.</returns>
    /// <exception cref="ArgumentException">Thrown when the embedding is not 1536 dimensions.</exception>
    public async Task<IReadOnlyList<BuilderKnowledgeChunk>> VectorSearchAsync(Guid authorizedTenantId, float[] embedding, int limit, CancellationToken token)
    {
        if (embedding.Length != 1536)
            throw new ArgumentException("A 1536-dimension embedding is required for vector search.");
        var vector = new Vector(embedding);
        await using var db = await factory.CreateAsync(authorizedTenantId, token);
        return await db.KnowledgeChunks.AsNoTracking()
            .Where(x => x.TenantId == authorizedTenantId && x.Embedding != null && x.IndexStatus == "indexed")
            .OrderBy(x => x.Embedding!.CosineDistance(vector))
            .Take(Math.Clamp(limit, 1, 50))
            .ToListAsync(token);
    }

    /// <summary>
    /// Searches published, indexed knowledge chunks for the application using cosine similarity.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant that owns the application.</param>
    /// <param name="applicationId">The identifier of the application to search.</param>
    /// <param name="embedding">The 1,536-dimension embedding used to rank matching document chunks.</param>
    /// <param name="limit">The maximum number of results to return, constrained to between 1 and 20.</param>
    /// <param name="token">A cancellation token that can cancel the search.</param>
    /// <returns>A read-only list of document search results ordered by cosine similarity.</returns>
    /// <exception cref="ArgumentException">Thrown when the embedding is not 1,536-dimensional or contains a non-finite value.</exception>
    public async Task<IReadOnlyList<SolutionDocumentSearchResult>> SearchApplicationAsync(
        Guid tenantId, Guid applicationId, float[] embedding, int limit, CancellationToken token)
    {
        if (embedding.Length != 1536 || embedding.Any(value => !float.IsFinite(value)))
            throw new ArgumentException("A 1536-dimension finite embedding is required for document search.");
        var vector = new Vector(embedding);
        await using var db = await factory.CreateAsync(tenantId, token);
        var ranked = await (
            from chunk in db.KnowledgeChunks.AsNoTracking()
            join document in db.KnowledgeDocuments.AsNoTracking()
                on new { chunk.TenantId, Id = chunk.DocumentId } equals new { document.TenantId, Id = document.Id }
            where chunk.TenantId == tenantId && document.ApplicationId == applicationId && document.Published
                && chunk.Embedding != null && chunk.IndexStatus == "indexed"
            select new
            {
                chunk.DocumentId,
                document.Title,
                document.Source,
                chunk.Ordinal,
                chunk.Content,
                Distance = chunk.Embedding!.CosineDistance(vector)
            })
            .OrderBy(item => item.Distance)
            .Take(Math.Clamp(limit, 1, 20))
            .ToListAsync(token);
        return ranked.Select(item => new SolutionDocumentSearchResult(item.DocumentId, item.Title,
            item.Source, item.Ordinal, item.Content, Math.Max(0, 1 - item.Distance))).ToArray();
    }

    /// <summary>
    /// Lists the knowledge documents associated with an application.
    /// </summary>
    /// <param name="tenantId">The tenant identifier used to create the tenant-scoped database context.</param>
    /// <param name="applicationId">The application identifier used to select its knowledge documents.</param>
    /// <param name="token">The cancellation token used to cancel the operation.</param>
    /// <returns>A task whose result contains the matching documents ordered by creation time in descending order.</returns>
    public async Task<IReadOnlyList<BuilderKnowledgeDocument>> ListApplicationDocumentsAsync(
        Guid tenantId, Guid applicationId, CancellationToken token)
    {
        await using var db = await factory.CreateAsync(tenantId, token);
        return await db.KnowledgeDocuments.AsNoTracking()
            .Where(document => document.TenantId == tenantId && document.ApplicationId == applicationId
                && document.Key.StartsWith($"solution:{applicationId:N}:"))
            .OrderByDescending(document => document.CreatedAt)
            .ToListAsync(token);
    }

    /// <summary>
    /// Publishes a knowledge document.
    /// </summary>
    /// <param name="tenantId">The unique identifier of the tenant.</param>
    /// <param name="documentId">The unique identifier of the document.</param>
    /// <param name="token">A cancellation token that can be used to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous publish operation.</returns>
    /// <exception cref="KeyNotFoundException">The knowledge document was not found.</exception>
    public async Task PublishAsync(Guid tenantId, Guid documentId, CancellationToken token)
    {
        await using var db = await factory.CreateAsync(tenantId, token);
        var document = await db.KnowledgeDocuments.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == documentId, token)
            ?? throw new KeyNotFoundException("Knowledge document was not found.");
        document.Published = true;
        document.PublishedAt = DateTimeOffset.UtcNow;
        document.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(token);
        await audit.Record(new CreateAuditEventRequest(tenantId, "knowledge.document.published", "knowledge-document", document.Id, null), accessor.HttpContext?.User ?? new System.Security.Claims.ClaimsPrincipal(), accessor.HttpContext?.TraceIdentifier, token);
    }
}
