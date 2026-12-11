 
namespace UppaFederation.UppaIntelligence;

/// <summary>
/// Represents the HTTP client helper to create ChatGPT requests
/// </summary>
public partial class ChatGptHttpClientHelper : IArtificialIntelligenceHttpClientHelper
{ 
    /// <summary>
    /// Configure client
    /// </summary>
    /// <param name="httpClient">HTTP client for configuration</param>
    public virtual void ConfigureClient(HttpClient httpClient)
    {
        httpClient.BaseAddress = new Uri(ArtificialIntelligenceDefaults.ChatGptBaseApiUrl);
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
        request.Headers.TryAddWithoutValidation(HeaderNames.Authorization, $"Bearer {settings.ChatGptApiKey}");

        var data = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["model"] = ArtificialIntelligenceDefaults.ChatGptApiModel,
            ["input"] = query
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
        if (!response.RootElement.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
            return string.Empty;

        foreach (var item in output.EnumerateArray())
        {
            if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var part in content.EnumerateArray())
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
        var usage = response.RootElement.TryGetProperty("usage", out var usageElement) ? usageElement : default;
        var inputTokens = ReadInt(usage, "input_tokens");
        var outputTokens = ReadInt(usage, "output_tokens");
        var totalTokens = ReadInt(usage, "total_tokens");
        return $"Input tokens: {inputTokens}{Environment.NewLine}Output tokens: {outputTokens}{Environment.NewLine}Total tokens: {totalTokens}";
    }

    /// <summary>
    /// Reads a 32-bit integer property from a JSON object.
    /// </summary>
    /// <param name="element">The JSON element to inspect.</param>
    /// <param name="propertyName">The name of the property to read.</param>
    /// <returns>The property's 32-bit integer value, or 0 when the element is not an object or the property is missing or not a
    /// valid 32-bit integer.</returns>
    private static int ReadInt(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value) &&
        value.TryGetInt32(out var result) ? result : 0;
     
}
