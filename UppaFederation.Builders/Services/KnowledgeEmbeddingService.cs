using System.Net.Http.Headers; 
using Microsoft.Extensions.AI;
using Pgvector;

namespace UppaFederation.Builders.Services;
 
/// <summary>
/// Generates and indexes vector embeddings for tenant knowledge document chunks.
/// </summary>
/// <param name="factory">Creates tenant-specific database contexts.</param>
/// <param name="clients">Creates HTTP clients for external embedding providers.</param>
/// <param name="configuration">Provides embedding provider and model settings.</param>
/// <param name="secrets">Resolves references to external provider API keys.</param>
/// <param name="generator">Generates native embeddings when no external endpoint is configured.</param>
public sealed class KnowledgeEmbeddingService(
    TenantRuntimeContextFactory factory, IHttpClientFactory clients, IConfiguration configuration, ISecretResolver secrets,
    IEmbeddingGenerator<string, Embedding<float>> generator)
{
    /// <summary>
    /// Indexes unindexed knowledge chunks for a document by generating and storing embeddings.
    /// </summary>
    /// <remarks>Chunks retain the embedding model name and dimensions after each chunk is indexed.</remarks>
    /// <param name="tenantId">The tenant identifier used to create the tenant database context.</param>
    /// <param name="documentId">The document identifier whose unindexed knowledge chunks are indexed.</param>
    /// <param name="token">The token that cancels the indexing operation.</param>
    /// <returns>The number of knowledge chunks successfully indexed.</returns>
    public async Task<int> IndexAsync(Guid tenantId, Guid documentId, CancellationToken token)
    {
        var model = string.IsNullOrWhiteSpace(configuration["AI:Embeddings:Endpoint"])
            ? "aspire-ollama-embedding"
            : string.IsNullOrWhiteSpace(configuration["AI:Embeddings:Model"])
                ? "external-embedding-model"
                : configuration["AI:Embeddings:Model"]!;

        await using var db = await factory.CreateAsync(tenantId, token);
        var chunks = await db.KnowledgeChunks.Where(x => x.DocumentId == documentId && x.IndexStatus != "indexed")
            .OrderBy(x => x.Ordinal).ToListAsync(token);
        var count = 0;
        foreach (var chunk in chunks)
        {
            var numbers = await CreateEmbeddingAsync(chunk.Content, token);
            chunk.Embedding = new Vector(numbers);
            chunk.EmbeddingDimensions = numbers.Length;
            chunk.EmbeddingModel = model;
            chunk.IndexStatus = "indexed";
            chunk.IndexedAt = DateTimeOffset.UtcNow;
            chunk.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
            count++;
        }
        return count;
    }

    /// <summary>
    /// Creates an embedding vector for the specified text.
    /// </summary>
    /// <param name="text">The text for which to create the embedding.</param>
    /// <param name="token">A token to cancel the embedding operation.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the embedding vector.</returns>
    /// <exception cref="InvalidOperationException">The external embeddings model is missing or the configured endpoint is not a valid HTTPS URL.</exception>
    public async Task<float[]> CreateEmbeddingAsync(string text, CancellationToken token)
    {
        var endpoint = configuration["AI:Embeddings:Endpoint"];
        var model = configuration["AI:Embeddings:Model"];
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            var nativeVector = await generator.GenerateVectorAsync(text, options: null, cancellationToken: token);
            return ToDatabaseVector(nativeVector.Span);
        }
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("AI:Embeddings:Model is required when an external embeddings endpoint is configured.");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("AI:Embeddings:Endpoint must be an HTTPS URL.");

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(new { model, input = text })
        };
        var keyReference = configuration["AI:Embeddings:ApiKeyReference"];
        if (!string.IsNullOrWhiteSpace(keyReference))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.Resolve(keyReference));
        using var response = await clients.CreateClient("builders-public-outbound").SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
        var numbers = json.RootElement.GetProperty("data")[0].GetProperty("embedding")
            .EnumerateArray().Select(x => x.GetSingle()).ToArray();
        return ToDatabaseVector(numbers);
    }

    /// <summary>
    /// Converts an embedding vector to a 1,536-element database vector.
    /// </summary>
    /// <param name="vector">The embedding vector to validate and convert.</param>
    /// <returns>A 1,536-element array containing the embedding values followed by zero-filled values if needed.</returns>
    /// <exception cref="InvalidOperationException">The vector is empty, contains more than 1,536 values, or contains a non-finite value.</exception>
    private static float[] ToDatabaseVector(ReadOnlySpan<float> vector)
    {
        var values = vector.ToArray();
        if (values.Length is < 1 or > 1536 || values.Any(value => !float.IsFinite(value)))
            throw new InvalidOperationException("The embedding provider must return between 1 and 1536 finite values.");
        Array.Resize(ref values, 1536);
        return values;
    }
}
