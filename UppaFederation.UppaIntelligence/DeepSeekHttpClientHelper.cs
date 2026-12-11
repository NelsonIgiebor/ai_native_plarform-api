
namespace UppaFederation.UppaIntelligence;

/// <summary>
/// Represents the HTTP client helper to create DeepSeek requests
/// </summary>
public partial class DeepSeekHttpClientHelper : IArtificialIntelligenceHttpClientHelper
{ 
    /// <summary>
    /// Configure client
    /// </summary>
    /// <param name="httpClient">HTTP client for configuration</param>
    public virtual void ConfigureClient(HttpClient httpClient)
    {
        httpClient.BaseAddress = new Uri(ArtificialIntelligenceDefaults.DeepSeekBaseApiUrl);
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
        request.Headers.TryAddWithoutValidation(HeaderNames.Authorization, $"Bearer {settings.DeepSeekApiKey}");

        var data = JsonSerializer.Serialize(new
        {
            messages = new List<Dictionary<string, string>> { new() { ["content"] = query, ["role"] = "system" } },
            model = ArtificialIntelligenceDefaults.DeepSeekApiModel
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
        if (!response.RootElement.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var choice in choices.EnumerateArray())
            if (choice.TryGetProperty("message", out var message) &&
                message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                return content.GetString() ?? string.Empty;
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
        var promptTokens = ReadInt(usage, "prompt_tokens");
        var completionTokens = ReadInt(usage, "completion_tokens");
        var totalTokens = ReadInt(usage, "total_tokens");
        return $"Prompt tokens: {promptTokens}{Environment.NewLine}Completion tokens: {completionTokens}{Environment.NewLine}Total tokens: {totalTokens}";
    }

    /// <summary>
    /// Reads a 32-bit integer property from a JSON object.
    /// </summary>
    /// <param name="element">The JSON element to inspect.</param>
    /// <param name="propertyName">The name of the property to read.</param>
    /// <returns>The property's 32-bit integer value, or 0 when the property is missing or invalid.</returns>
    private static int ReadInt(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var value) &&
        value.TryGetInt32(out var result) ? result : 0;
     
}
