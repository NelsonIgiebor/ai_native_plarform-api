using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using SorteFederation.Designer.Contracts;

namespace SorteFederation.Notifications;

public sealed record EmailRequestV1(Guid TemplateId, int TemplateRevision, JsonElement Template, string Recipient, Dictionary<string, string> Variables);

public sealed record EmailJobV1(int SchemaVersion, Guid TenantId, Guid UserId, EmailRequestV1 Message, Guid? ScheduleId = null, int? ScheduleRevision = null, string? DispatchId = null);

public sealed record RenderedEmail(string Subject, string Html, string PlainText);

public interface IEmailSender { Task SendAsync(string recipient, RenderedEmail email, string dispatchId, CancellationToken ct); }

public static partial class EmailRenderer
{
    public static RenderedEmail Render(EmailRequestV1 request)
    {
        if (request.TemplateId == Guid.Empty || request.TemplateRevision < 1 || DesignerDefinitionValidator.Validate("email", request.Template).Length > 0)
            throw new ArgumentException("Invalid email template snapshot.");

        if (request.Recipient is null || request.Recipient.Length > 254 || !MailAddress.TryCreate(request.Recipient, out var address) || address.Address != request.Recipient ||
            request.Recipient.IndexOfAny(['\r', '\n']) >= 0) throw new ArgumentException("Provide one email recipient.");

        var declared = request.Template.GetProperty("variables").EnumerateArray().Select(x => x.GetString()!).ToHashSet();

        if (request.Variables is null || !declared.SetEquals(request.Variables.Keys) || request.Variables.Any(x => x.Value is null || x.Value.Length > 4096))
            throw new ArgumentException("Provide exactly the declared template variables.");

        string Substitute(string text, Func<string, string> encode) => Placeholder().Replace(text, m => encode(request.Variables[m.Groups[1].Value]));

        string Text(string text) => Substitute(text, x => x);

        string HtmlText(string text) => Substitute(WebUtility.HtmlEncode(text), WebUtility.HtmlEncode);

        var subject = Text(request.Template.GetProperty("subject").GetString()!);

        if (subject.Length > 200 || subject.IndexOfAny(['\r', '\n']) >= 0) throw new ArgumentException("Invalid rendered email subject.");

        var html = new StringBuilder("<!doctype html><html><body>");

        if (request.Template.TryGetProperty("previewText", out var preview)) html.Append("<div style=\"display:none\">").Append(HtmlText(preview.GetString()!)).Append("</div>");

        foreach (var block in request.Template.GetProperty("blocks").EnumerateArray())
        {
            var type = block.GetProperty("type").GetString();
            var text = block.TryGetProperty("text", out var content) ? HtmlText(content.GetString()!) : "";
            switch (type)
            {
                case "heading": html.Append("<h2>").Append(text).Append("</h2>"); break;
                case "text": html.Append("<p>").Append(text).Append("</p>"); break;
                case "divider": html.Append("<hr>"); break;
                case "button":
                    var raw = block.GetProperty("url").GetString()!;
                    var authorityEnd = raw.IndexOf('/', 8); var authority = authorityEnd < 0 ? raw : raw[..authorityEnd];
                    if (authority.Contains("{{")) throw new ArgumentException("URL variables cannot change the destination host.");
                    var url = Substitute(raw, Uri.EscapeDataString);
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length > 0) throw new ArgumentException("Invalid email link.");
                    html.Append("<p><a href=\"").Append(WebUtility.HtmlEncode(url)).Append("\">").Append(text).Append("</a></p>"); break;
            }
            if (html.Length > 65536) throw new ArgumentException("Rendered email is too large.");
        }

        html.Append("</body></html>"); var plain = Text(request.Template.GetProperty("plainText").GetString()!);

        if (Encoding.UTF8.GetByteCount(html.ToString()) + Encoding.UTF8.GetByteCount(plain) > 65536) throw new ArgumentException("Rendered email is too large.");
        return new(subject, html.ToString(), plain);
    }

    [GeneratedRegex(@"\{\{([A-Za-z][A-Za-z0-9_]{0,63})\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

}

// SMTP is an administrator-owned connection, never a host or credential supplied by designer JSON.
public sealed class SmtpEmailSender(IConfiguration config) : IEmailSender
{
    public async Task SendAsync(string recipient, RenderedEmail email, string dispatchId, CancellationToken ct)
    {
        var host = config["Notifications:Smtp:Host"]; var from = config["Notifications:Smtp:From"];

        if (!config.GetValue("Notifications:Enabled", false) || string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("Email delivery is not configured.");

        using var message = new MailMessage
        {
            From = new MailAddress(from),
            Subject = email.Subject,
            Body = email.PlainText,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8
        };

        message.To.Add(new MailAddress(recipient));

        message.Headers.Add("X-Sorte-Dispatch-Id", dispatchId);

        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(email.Html, Encoding.UTF8, "text/html"));

        using var smtp = new SmtpClient(host, config.GetValue("Notifications:Smtp:Port", 587)) { EnableSsl = true, UseDefaultCredentials = false };

        if (config["Notifications:Smtp:Username"] is { Length: > 0 } username) smtp.Credentials = new NetworkCredential(username, config["Notifications:Smtp:Password"]);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(10));

        await smtp.SendMailAsync(message, deadline.Token);
    }
}
