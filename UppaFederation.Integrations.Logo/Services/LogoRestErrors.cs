using System.Net;
using Newtonsoft.Json.Linq;

namespace UppaFederation.Integrations.Logo.Services;

/// <summary>
/// Turns a failed Logo REST response into a readable message and a list of details. Logo answers in several
/// shapes: {"Message": ..., "ModelState": {"ValError0": [...]}}, OAuth style {"error", "error_description"},
/// ASP.NET exception bodies, or plain text.
/// </summary>
public static class LogoRestErrors
{
    private const int MaxLength = 1000;

    public static (string Message, List<string> Errors) Extract(HttpStatusCode statusCode, string? content, string? transportError)
    {
        var errors = new List<string>();
        string? message = null;

        if (!string.IsNullOrWhiteSpace(content))
        {
            try
            {
                var token = JToken.Parse(content);
                if (token is JObject obj)
                {
                    message = Text(obj, "Message") ?? Text(obj, "error_description") ?? Text(obj, "ExceptionMessage") ?? Text(obj, "error");
                    if (obj.GetValue("ModelState", StringComparison.OrdinalIgnoreCase) is JObject modelState)
                        foreach (var property in modelState.Properties())
                            errors.AddRange(Strings(property.Value));
                    if (obj.GetValue("Errors", StringComparison.OrdinalIgnoreCase) is JToken list)
                        errors.AddRange(Strings(list));
                    if (Text(obj, "ExceptionMessage") is { } exception && exception != message)
                        errors.Add(exception);
                }
                else
                {
                    errors.AddRange(Strings(token));
                }
            }
            catch (Newtonsoft.Json.JsonException)
            {
                message = content;
            }
        }

        errors = errors.Where(e => !string.IsNullOrWhiteSpace(e)).Select(Truncate).Distinct().ToList();
        message ??= errors.FirstOrDefault() ?? transportError;
        message = string.IsNullOrWhiteSpace(message)
            ? $"Logo REST isteği başarısız oldu (HTTP {(int)statusCode})."
            : Truncate(message);
        return (message, errors);
    }

    private static string? Text(JObject obj, string name) =>
        obj.GetValue(name, StringComparison.OrdinalIgnoreCase) is JValue { Type: JTokenType.String } value
            ? (string?)value.Value
            : null;

    private static IEnumerable<string> Strings(JToken token) => token switch
    {
        JArray array => array.SelectMany(Strings),
        JValue value when value.Type == JTokenType.String => new[] { (string)value.Value! },
        JObject obj => obj.Properties().SelectMany(p => Strings(p.Value)),
        _ => Array.Empty<string>()
    };

    private static string Truncate(string text) =>
        text.Length <= MaxLength ? text : text[..MaxLength] + "…";
}
