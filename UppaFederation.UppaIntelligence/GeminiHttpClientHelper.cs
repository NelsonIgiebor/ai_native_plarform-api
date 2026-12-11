
namespace UppaFederation.UppaIntelligence;

/// <summary>
/// Represents the HTTP client helper to create Gemini requests
/// </summary>
public partial class GeminiHttpClientHelper : IArtificialIntelligenceHttpClientHelper
{ 
    /// <summary>
    /// Configure client
    /// </summary>
    /// <param name="httpClient">HTTP client for configuration</param>
    public virtual void ConfigureClient(HttpClient httpClient)
    {
        httpClient.BaseAddress = new Uri(ArtificialIntelligenceDefaults.GeminiBaseApiUrl);
    }

    /// <summary>
    /// Create HTTP request
    /// </summary>
    /// <param name="settings">Artificial intelligence settings</param>
    /// <param name="query">query to send into artificial intelligence host</param>
    /// <returns>Created HttpRequestMessage</returns>
    public virtual HttpRequestMessage CreateRequest(ArtificialIntelligenceSettings settings, string query)
    {
        var request = new HttpRequestMessage { Method = HttpMethod.Post };
        request.Headers.TryAddWithoutValidation(ArtificialIntelligenceDefaults.GeminiApiKeyHeader, settings.GeminiApiKey);

        var data = JsonSerializer.Serialize(new
        {
            contents = new { parts = new[] { new { text = query } } }
        });

        request.Content = new StringContent(data, Encoding.UTF8, MimeTypes.ApplicationJson);

        return request;
    }

    /// <summary>
    /// Parse response
    /// </summary>
    /// <param name="responseText">Response text to parse</param>
    /// <returns>Generated text from artificial intelligence host</returns>
    public virtual string ParseResponse(string responseText)
    {
        using var response = JsonDocument.Parse(responseText);
        if (!response.RootElement.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var candidate in candidates.EnumerateArray())
        {
            if (!candidate.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var part in parts.EnumerateArray())
                if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    return text.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    /// <summary>
    /// Gets tokens usage information
    /// </summary>
    /// <param name="responseText">Text of response from AI service to get token usage information</param>
    /// <returns>Tokens usage information</returns>
    public virtual string GetTokensInfo(string responseText)
    {
        using var response = JsonDocument.Parse(responseText);
        var usage = response.RootElement.TryGetProperty("usageMetadata", out var usageElement) ? usageElement : default;
        var promptTokens = ReadInt(usage, "promptTokenCount");
        var candidateTokens = ReadInt(usage, "candidatesTokenCount");
        var thoughtTokens = ReadInt(usage, "thoughtsTokenCount");
        var totalTokens = ReadInt(usage, "totalTokenCount");

        return $"Prompt tokens: {promptTokens}{Environment.NewLine}Candidate tokens: {candidateTokens}{Environment.NewLine}Thought tokens: {thoughtTokens}{Environment.NewLine}Total tokens: {totalTokens}";
    }

    /// <summary>
    /// Reads a 32-bit integer property from a JSON object.
    /// </summary>
    /// <param name="element">The JSON element to inspect.</param>
    /// <param name="propertyName">The name of the property to read.</param>
    /// <returns>The property's 32-bit integer value, or 0 if the property is missing or is not a 32-bit integer.</returns>
    private static int ReadInt(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value) &&
        value.TryGetInt32(out var result) ? result : 0;
     
}
