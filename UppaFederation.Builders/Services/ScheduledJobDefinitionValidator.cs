using System.Net;
using System.Net.Mail;
using System.Text.Json;

namespace UppaFederation.Builders.Services;

public static class ScheduledJobDefinitionValidator
{
    public static bool IsSupportedAction(string actionType) => actionType is
        "event.audit" or "notification.create" or "workflow.start" or "report.generate" or "email.send" or "http.request";

    public static bool IsValidAction(string actionType, JsonElement action, out string error)
    {
        string? Read(string key) => action.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        bool ValidReportEmail()
        {
            if (!action.TryGetProperty("email", out var email)) return true;
            if (email.ValueKind != JsonValueKind.Object || !email.TryGetProperty("to", out var to) ||
                to.ValueKind != JsonValueKind.String || !MailAddress.TryCreate(to.GetString(), out _)) return false;
            foreach (var optional in new[] { "subject", "body" })
                if (email.TryGetProperty(optional, out var field) &&
                    (field.ValueKind != JsonValueKind.String || field.GetString()!.Length > (optional == "subject" ? 200 : 10_000))) return false;
            return true;
        }

        bool ValidRecipients(JsonElement payload)
        {
            if (!payload.TryGetProperty("to", out var to)) return false;
            var recipients = to.ValueKind switch
            {
                JsonValueKind.String => new[] { to.GetString() ?? string.Empty },
                JsonValueKind.Array => to.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty).ToArray(),
                _ => Array.Empty<string>()
            };
            return recipients.Length is > 0 and <= 25 &&
                recipients.All(value => value.Length <= 254 && MailAddress.TryCreate(value, out var address) &&
                    string.Equals(address.Address, value, StringComparison.OrdinalIgnoreCase) && value.IndexOfAny(['\r', '\n']) < 0) &&
                recipients.Distinct(StringComparer.OrdinalIgnoreCase).Count() == recipients.Length;
        }

        var valid = actionType switch
        {
            "notification.create" => !string.IsNullOrWhiteSpace(Read("recipientId")) &&
                !string.IsNullOrWhiteSpace(Read("title")) && !string.IsNullOrWhiteSpace(Read("message")),
            "workflow.start" => Guid.TryParse(Read("workflowId"), out _) && Guid.TryParse(Read("recordId"), out _),
            "report.generate" => (Read("reportKey") is null || Read("reportKey")!.Length <= 120) && ValidReportEmail(),
            "email.send" => ValidRecipients(action) && !string.IsNullOrWhiteSpace(Read("subject")) &&
                !string.IsNullOrWhiteSpace(Read("body")) && Read("subject")!.Length <= 200 && Read("body")!.Length <= 10_000,
            "http.request" => Uri.TryCreate(Read("url"), UriKind.Absolute, out var apiUri) &&
                apiUri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(apiUri.UserInfo) &&
                !IPAddress.TryParse(apiUri.Host, out _) && Read("method") is { } method &&
                new[] { "GET", "POST", "PUT", "PATCH", "DELETE" }.Contains(method, StringComparer.OrdinalIgnoreCase),
            "event.audit" => Read("event") is { Length: > 0 and <= 120 },
            _ => false
        };
        error = actionType switch
        {
            "notification.create" => "Notification actions need recipientId, title, and message.",
            "workflow.start" => "Workflow actions need valid workflowId and recordId values.",
            "report.generate" => "Report key must be up to 120 characters. Optional email needs a valid recipient and bounded subject/body.",
            "email.send" => "Email actions need 1 to 25 valid, unique recipients, a subject up to 200 characters, and a body up to 10,000 characters.",
            "http.request" => "API actions need an HTTPS DNS hostname and a supported HTTP method.",
            "event.audit" => "Audit actions need an event name up to 120 characters.",
            _ => "Action details are invalid."
        };
        return valid;
    }
}
