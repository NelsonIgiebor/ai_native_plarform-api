using OllamaSharp;

namespace UppaFederation.Builders.Services.Ollama;

/// <summary>
/// Provides Ollama clients for chat and embeddings operations.
/// </summary>
/// <param name="chatOllama">The Ollama client used for chat operations.</param>
/// <param name="embeddingsOllama">The Ollama client used for embeddings operations.</param>
public class OllamaService(
[FromKeyedServices("chat")] IOllamaApiClient chatOllama,
[FromKeyedServices("embeddings")] IOllamaApiClient embeddingsOllama)
{
    // Use ollama clients...
}