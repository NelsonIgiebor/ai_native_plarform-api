
using UppaFederation.Shared.Models;
using MailKit.Security;
using MimeKit;  

using ContentType = MimeKit.ContentType;

namespace UppaFederation.Builders.Services;

public interface IMailKitService
{
    Task<bool> SendAsync(Guid tenantId, MailData mailData, CancellationToken ct = default, bool isHtml = true);
    Task<bool> SendWithAttachedFileAsync(Guid tenantId, MailDataWithAttachments mailData, CancellationToken ct = default);
    Task<bool> SendWithAttachmentsAsync(Guid tenantId, MailData mailData, Multipart multipart, CancellationToken ct = default);
}

/// <summary>
/// Provides tenant-configured email delivery through SMTP using MailKit.
/// </summary>
/// <remarks>Loads and validates tenant mail settings, supports HTML, plain-text, and attachment-based messages,
/// and reports send failures without propagating exceptions.</remarks>
public sealed class MailKitService : IMailKitService
{
    private readonly ILogger<MailKitService> _logger;
    private readonly IServiceScopeFactory _serviceScopeFactory;

    public MailKitService(
        IServiceScopeFactory serviceScopeFactory,
        ILogger<MailKitService> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
    }

    /// <summary>
    /// Sends an email message asynchronously using the tenant's mail settings.
    /// </summary>
    /// <remarks>Returns false if the tenant settings are invalid or an error occurs while sending.</remarks>
    /// <param name="tenantId">The identifier of the tenant whose mail settings are used.</param>
    /// <param name="mailData">The recipient, subject, and body information for the email.</param>
    /// <param name="ct">The cancellation token used to cancel the send operation.</param>
    /// <param name="isHtml">Whether the message body is formatted as HTML; otherwise, the body is sent as plain text.</param>
    /// <returns>true when the email is sent successfully; otherwise, false.</returns>
    public async Task<bool> SendAsync(Guid tenantId, MailData mailData, CancellationToken ct = default, bool isHtml = true)
    {
        try
        {
            var settings = await LoadSettingsAsync(tenantId);

            if (!ValidateSettings(settings))
                return false;

            var mail = new MimeMessage();
            AddMailAddresses(mail, mailData, settings);

            var bodyBuilder = isHtml
                ? new BodyBuilder { HtmlBody = mailData.Body }
                : new BodyBuilder { TextBody = mailData.Body };
            mail.Subject = mailData.Subject;
            mail.Body = bodyBuilder.ToMessageBody();

            return await SendMailAsync(mail, settings, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending email to {To}.", mailData.To);
            return false;
        }
    }

    /// <summary>
    /// Sends an email with file attachments to its configured recipients.
    /// </summary>
    /// <remarks>Returns <see langword="false"/> when mail settings are invalid or an error occurs while
    /// sending the email.</remarks>
    /// <param name="tenantId">The identifier of the tenant used to load the mail settings.</param>
    /// <param name="mailData">The email content and attachments to send.</param>
    /// <param name="ct">A cancellation token that can be used to cancel the operation.</param>
    /// <returns><see langword="true"/> when the email is sent successfully; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> SendWithAttachedFileAsync(Guid tenantId, MailDataWithAttachments mailData, CancellationToken ct = default)
    {
        try
        {
            var settings = await LoadSettingsAsync(tenantId);

            if (!ValidateSettings(settings))
                return false;

            var mail = new MimeMessage();
            AddMailWithAttachmentAddresses(mail, mailData, settings);

            var bodyBuilder = new BodyBuilder { HtmlBody = mailData.Body };

            if (mailData.Attachments != null)
            {
                foreach (var attachment in mailData.Attachments.Where(a => a.Length > 0))
                {
                    using var memoryStream = new MemoryStream();
                    await attachment.CopyToAsync(memoryStream, ct);
                    bodyBuilder.Attachments.Add(
                        attachment.FileName,
                        memoryStream.ToArray(),
                        ContentType.Parse(attachment.ContentType));
                }
            }

            mail.Subject = mailData.Subject;
            mail.Body = bodyBuilder.ToMessageBody();

            return await SendMailAsync(mail, settings, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending email with attachments to {To}.", mailData.To);
            return false;
        }
    }

    /// <summary>
    /// Sends an email with multipart attachments to the configured recipients.
    /// </summary>
    /// <remarks>Returns <see langword="false"/> when tenant settings are unavailable or invalid, or when
    /// sending fails.</remarks>
    /// <param name="tenantId">The identifier of the tenant whose email settings are used.</param>
    /// <param name="mailData">The recipient and subject information for the email.</param>
    /// <param name="multipart">The multipart email body containing its attachments.</param>
    /// <param name="ct">The cancellation signal for the send operation.</param>
    /// <returns><see langword="true"/> when the email is sent successfully; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> SendWithAttachmentsAsync(Guid tenantId, MailData mailData, Multipart multipart, CancellationToken ct = default)
    {
        try
        {
            var settings = await LoadSettingsAsync(tenantId);

            if (!ValidateSettings(settings))
                return false;

            var email = new MimeMessage
            {
                Subject = mailData.Subject,
                Body = multipart
            };

            email.From.Add(new MailboxAddress(settings.DisplayName, settings.From));
            AddToRecipients(email, mailData);

            return await SendMailAsync(email, settings, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending email with multipart attachments to {To}.", mailData.To);
            return false;
        }
    }
     
    /// <summary>
    /// Loads the email settings for the specified tenant.
    /// </summary>
    /// <param name="tenantId">The unique identifier of the tenant.</param>
    /// <returns>The email settings associated with the tenant.</returns>
    private async Task<EmailSettings> LoadSettingsAsync(Guid tenantId)
    {
        using var scope = _serviceScopeFactory.CreateScope();
        var loadEmailSettings = scope.ServiceProvider.GetRequiredService<LoadEmailSettings>();
        return await loadEmailSettings.EmailSettingAsync(tenantId);
    }

    /// <summary>
    /// Validates the required SMTP host and authentication settings.
    /// </summary>
    /// <param name="settings">The email settings to validate.</param>
    /// <returns><see langword="true"/> when the settings are valid; otherwise, <see langword="false"/>.</returns>
    private bool ValidateSettings(EmailSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            _logger.LogError("SMTP Host is not configured.");
            return false;
        }

        var hasUserName = !string.IsNullOrWhiteSpace(settings.UserName);
        var hasPassword = !string.IsNullOrWhiteSpace(settings.Password);
        if (hasUserName != hasPassword)
        {
            _logger.LogError("SMTP username and password must either both be configured or both be empty.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Resolves the secure socket option configured for email delivery.
    /// </summary>
    /// <param name="settings">The email settings that determine the secure socket option.</param>
    /// <returns>The SSL-on-connect option when SSL is enabled, STARTTLS when StartTLS is enabled, or automatic negotiation
    /// otherwise.</returns>
    private SecureSocketOptions ResolveSecureOption(EmailSettings settings)
    {
        if (settings.EnableSsl == true)
            return SecureSocketOptions.SslOnConnect;

        if (settings.UseStartTls == true)
            return SecureSocketOptions.StartTls;

        return SecureSocketOptions.Auto;
    }

    /// <summary>
    /// Sends an email message through an SMTP server.
    /// </summary>
    /// <remarks>Retries failed send attempts up to three times with a two-second delay between
    /// attempts.</remarks>
    /// <param name="mail">The email message to send.</param>
    /// <param name="settings">The SMTP server connection and authentication settings.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns><see langword="true"/> when the email is sent successfully; otherwise, <see langword="false"/>.</returns>
    private async Task<bool> SendMailAsync(MimeMessage mail, EmailSettings settings, CancellationToken ct)
    {
        var secureOption = ResolveSecureOption(settings);

        using var smtp = new MailKit.Net.Smtp.SmtpClient();

        smtp.Connected += (_, _) =>
            _logger.LogInformation("Connected to SMTP server {Host}:{Port}.", settings.Host, settings.Port);

        smtp.Authenticated += (_, _) =>
            _logger.LogInformation("Authenticated to SMTP server {Host}:{Port}.", settings.Host, settings.Port);

        smtp.MessageSent += (_, _) =>
            _logger.LogInformation("Mail successfully sent.");

        smtp.Disconnected += (_, _) =>
            _logger.LogInformation("Disconnected from SMTP server {Host}:{Port}.", settings.Host, settings.Port);

        try
        {
            await smtp.ConnectAsync(settings.Host, settings.Port ?? 587, secureOption, ct);

            if (!smtp.IsConnected)
            {
                _logger.LogError("Failed to connect to SMTP server {Host}:{Port}.", settings.Host, settings.Port);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(settings.UserName))
            {
                await smtp.AuthenticateAsync(settings.UserName, settings.Password, ct);

                if (!smtp.IsAuthenticated)
                {
                    _logger.LogError("Failed to authenticate with SMTP server {Host}:{Port}.", settings.Host, settings.Port);
                    return false;
                }
            }

            await Policy
                .Handle<Exception>()
                .WaitAndRetryAsync(
                    retryCount: 3,
                    sleepDurationProvider: _ => TimeSpan.FromSeconds(2),
                    onRetry: (ex, ts, attempt, _) =>
                        _logger.LogWarning(
                            "Retry {Attempt}/3 sending email due to: {Message}. Waiting {Seconds}s.",
                            attempt, ex.Message, ts.TotalSeconds))
                .ExecuteAsync(() => smtp.SendAsync(new MailKit.Net.Smtp.SmtpSendRequest(mail), ct));

            await smtp.DisconnectAsync(true, ct);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email via {Host}:{Port}.", settings.Host, settings.Port);
            return false;
        }
    }

    /// <summary>
    /// Adds the sender, recipients, and optional reply-to address to an email message.
    /// </summary>
    /// <param name="mail">The MIME message to configure.</param>
    /// <param name="mailData">The email data containing the sender, recipients, and reply-to address.</param>
    /// <param name="settings">The default email settings used when mail data does not provide a value.</param>
    private static void AddMailAddresses(MimeMessage mail, MailData mailData, EmailSettings settings)
    {
        var fromAddress = mailData.From ?? settings.From;
        var displayName = mailData.DisplayName ?? settings.DisplayName;

        mail.From.Add(new MailboxAddress(displayName, fromAddress));
        mail.Sender = new MailboxAddress(displayName, fromAddress);

        AddToRecipients(mail, mailData);

        if (!string.IsNullOrWhiteSpace(mailData.ReplyTo))
            mail.ReplyTo.Add(new MailboxAddress(mailData.ReplyToName, mailData.ReplyTo));
    }

    /// <summary>
    /// Adds sender, recipient, reply-to, CC, and BCC addresses to a mail message.
    /// </summary>
    /// <param name="mail">The mail message to populate with addresses.</param>
    /// <param name="mailData">The mail data containing sender and recipient address values.</param>
    /// <param name="settings">The email settings providing default sender and display name values.</param>
    private static void AddMailWithAttachmentAddresses(MimeMessage mail, MailDataWithAttachments mailData, EmailSettings settings)
    {
        var fromAddress = mailData.From ?? settings.From;
        var displayName = mailData.DisplayName ?? settings.DisplayName;

        mail.From.Add(new MailboxAddress(displayName, fromAddress));
        mail.Sender = new MailboxAddress(displayName, fromAddress);

        if (!string.IsNullOrWhiteSpace(mailData.To))
            mail.To.Add(MailboxAddress.Parse(mailData.To));

        if (!string.IsNullOrWhiteSpace(mailData.ReplyTo))
            mail.ReplyTo.Add(new MailboxAddress(mailData.ReplyToName, mailData.ReplyTo));

        AddRecipients(mailData.Bcc, mail.Bcc);
        AddRecipients(mailData.Cc, mail.Cc);
    }

    /// <summary>
    /// Adds non-empty recipient email addresses to the address list.
    /// </summary>
    /// <param name="recipients">The recipient email addresses to add.</param>
    /// <param name="addressList">The address list that receives the parsed mailbox addresses.</param>
    private static void AddRecipients(List<string>? recipients, InternetAddressList addressList)
    {
        if (recipients is null) return;

        foreach (var email in recipients.Where(e => !string.IsNullOrWhiteSpace(e)))
        {
            addressList.Add(MailboxAddress.Parse(email.Trim()));
        }
    }

    /// <summary>
    /// Adds each valid recipient to the MIME message's recipient list.
    /// </summary>
    /// <remarks>Recipients that are empty or contain only whitespace are ignored.</remarks>
    /// <param name="mail">The MIME message that receives the recipients.</param>
    /// <param name="mailData">The mail data containing the recipient list or fallback recipient.</param>
    private static void AddToRecipients(MimeMessage mail, MailData mailData)
    {
        IEnumerable<string> recipients = mailData.Recipients.Count > 0 ? mailData.Recipients : new[] { mailData.To };
        foreach (var recipient in recipients.Where(value => !string.IsNullOrWhiteSpace(value)))
            mail.To.Add(MailboxAddress.Parse(recipient.Trim()));
    }


}
 
