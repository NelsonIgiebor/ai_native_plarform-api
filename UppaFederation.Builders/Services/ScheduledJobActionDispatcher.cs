using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using UppaFederation.Shared.Contracts;
using UppaFederation.Shared.Models;
using MimeKit;
using Microsoft.Extensions.Options;

namespace UppaFederation.Builders.Services;

public sealed record ScheduledJobActionContext(
    Guid JobId,
    Guid TenantId,
    Guid ApplicationId,
    string JobName,
    string ActionType,
    JsonElement Payload,
    DateTimeOffset TriggeredAtUtc);

public interface IScheduledJobActionHandler
{
    string ActionType { get; }
    Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken);
}

public interface IScheduledJobActionDispatcher
{
    Task DispatchAsync(BuilderScheduledJobMessage job, CancellationToken cancellationToken = default);
}

public sealed class ScheduledJobActionDispatcher(
    IServiceScopeFactory scopes,
    ILogger<ScheduledJobActionDispatcher> logger,
    IOptions<ScheduledJobRetryOptions> retryOptions) : IScheduledJobActionDispatcher
{
    public async Task DispatchAsync(BuilderScheduledJobMessage job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.JobId == Guid.Empty || job.TenantId == Guid.Empty || job.ApplicationId == Guid.Empty)
        {
            logger.LogWarning("Skipping scheduled action with missing job, tenant, or application ID.");
            return;
        }

        await using var scope = scopes.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<BuilderDbContext>();
        var persistedJob = await db.ScheduledJobs.SingleOrDefaultAsync(
            x => x.Id == job.JobId && x.TenantId == job.TenantId && x.ApplicationId == job.ApplicationId,
            cancellationToken);
        if (persistedJob is null || !persistedJob.Enabled)
        {
            logger.LogInformation("Skipping scheduled action for missing or disabled job {JobId}.", job.JobId);
            return;
        }

        var isOneTime = string.Equals(persistedJob.ScheduleType, "once", StringComparison.OrdinalIgnoreCase);
        var executionLeaseId = isOneTime ? job.ExecutionLeaseId : null;
        if (isOneTime && (executionLeaseId is null || persistedJob.ExecutionLeaseId != executionLeaseId))
        {
            logger.LogInformation("Skipping one-time scheduled job {JobId}: the execution lease is missing or stale.", job.JobId);
            return;
        }

        var triggeredAt = DateTimeOffset.UtcNow;
        var tenantName = await db.Tenants.AsNoTracking().Where(x => x.TenantId == persistedJob.TenantId)
            .Select(x => x.Name).SingleOrDefaultAsync(cancellationToken) ?? persistedJob.TenantId.ToString();
        var applicationName = await db.Applications.AsNoTracking().Where(x => x.Id == persistedJob.ApplicationId && x.TenantId == persistedJob.TenantId)
            .Select(x => x.Name).SingleOrDefaultAsync(cancellationToken) ?? persistedJob.ApplicationId.ToString();
        var run = new BuilderScheduledJobRun
        {
            TenantId = persistedJob.TenantId,
            JobId = persistedJob.Id,
            ApplicationId = persistedJob.ApplicationId,
            TenantName = tenantName,
            ApplicationName = applicationName,
            JobName = persistedJob.Key,
            ActionType = persistedJob.ActionType,
            Status = "Running",
            StartedAt = triggeredAt
        };
        db.ScheduledJobRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);

        JsonDocument document;
        try { document = JsonDocument.Parse(persistedJob.ActionJson); }
        catch (JsonException exception)
        {
            logger.LogError(exception,
                "Skipping scheduled occurrence for job {JobId}: its stored action payload is invalid JSON.", persistedJob.Id);
            await MarkRunCompletedAsync(db, persistedJob, DateTimeOffset.UtcNow, false, "The stored action payload is invalid JSON.", executionLeaseId, run, 0, cancellationToken);
            return;
        }

        using var parsedAction = document;
        if (parsedAction.RootElement.ValueKind != JsonValueKind.Object)
        {
            logger.LogError("Skipping scheduled occurrence for job {JobId}: its stored action payload is not a JSON object.", persistedJob.Id);
            await MarkRunCompletedAsync(db, persistedJob, DateTimeOffset.UtcNow, false, "The stored action payload must be a JSON object.", executionLeaseId, run, 0, cancellationToken);
            return;
        }

        var context = new ScheduledJobActionContext(persistedJob.Id, persistedJob.TenantId, persistedJob.ApplicationId,
            persistedJob.Key, persistedJob.ActionType, parsedAction.RootElement.Clone(), triggeredAt);

        var handlers = scope.ServiceProvider.GetServices<IScheduledJobActionHandler>().ToArray();

        var matches = handlers.Where(x => string.Equals(x.ActionType, persistedJob.ActionType, StringComparison.OrdinalIgnoreCase)).ToArray();

        if (matches.Length != 1)
        {
            logger.LogWarning("Skipping scheduled action {ActionType} for job {JobId}: found {HandlerCount} matching handlers.",
                persistedJob.ActionType, job.JobId, matches.Length);
            await MarkRunCompletedAsync(db, persistedJob, DateTimeOffset.UtcNow, false,
                $"No unique handler is registered for action type '{persistedJob.ActionType}'.", executionLeaseId, run, 0, cancellationToken);
            return;
        }

        logger.LogInformation("Executing scheduled action {ActionType} for job {JobId} in tenant {TenantId}.",
            persistedJob.ActionType, job.JobId, job.TenantId);
        var (retryCount, retryIntervals) = retryOptions.Value.GetValidatedPolicy();
        string? failure = null;
        var attemptCount = 0;
        for (var attempt = 0; ; attempt++)
        {
            attemptCount = attempt + 1;
            try
            {
                await matches[0].ExecuteAsync(context, cancellationToken);
                break;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                run.Status = "Interrupted";
                run.CompletedAt = DateTimeOffset.UtcNow;
                run.AttemptCount = attemptCount;
                run.ErrorSummary = "Execution was cancelled before completion.";
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }
            catch (Exception exception) when (attempt < retryCount)
            {
                var delaySeconds = retryIntervals[Math.Min(attempt, retryIntervals.Length - 1)];
                logger.LogWarning(exception,
                    "Scheduled action {ActionType} failed for job {JobId} on attempt {Attempt}; retrying after {DelaySeconds} seconds.",
                    persistedJob.ActionType, persistedJob.Id, attempt + 1, delaySeconds);
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken);
            }
            catch (Exception exception)
            {
                failure = $"Action failed after {attempt + 1} attempts. See server logs for scheduled job {persistedJob.Id}.";
                logger.LogError(exception,
                    "Scheduled action {ActionType} exhausted its retry policy for job {JobId}; this occurrence is being closed and the schedule will continue.",
                    persistedJob.ActionType, persistedJob.Id);
                break;
            }
        }

        await MarkRunCompletedAsync(db, persistedJob, DateTimeOffset.UtcNow, failure is null, failure, executionLeaseId, run, attemptCount, cancellationToken);
        if (failure is null)
            logger.LogInformation("Scheduled action occurrence {ActionType} finished for job {JobId}.", persistedJob.ActionType, job.JobId);
    }

    private async Task MarkRunCompletedAsync(BuilderDbContext db, UppaFederation.Builders.Data.Domain.BuilderScheduledJob persistedJob,
        DateTimeOffset completedAt, bool succeeded, string? error, Guid? expectedLeaseId, BuilderScheduledJobRun run,
        int attemptCount, CancellationToken cancellationToken)
    {
        run.CompletedAt = completedAt;
        run.AttemptCount = attemptCount;
        run.Status = succeeded ? "Succeeded" : "Failed";
        run.ErrorSummary = error;
        if (string.Equals(persistedJob.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
        {
            if (expectedLeaseId is null)
            {
                run.Status = "Interrupted";
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            var updated = await db.ScheduledJobs
                .Where(job => job.Id == persistedJob.Id && job.TenantId == persistedJob.TenantId && job.Enabled &&
                    job.LastRunAt == null && job.ExecutionLeaseId == expectedLeaseId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(job => job.LastRunAt, completedAt)
                    .SetProperty(job => job.LastRunSucceeded, succeeded)
                    .SetProperty(job => job.LastRunError, error)
                    .SetProperty(job => job.Enabled, false)
                    .SetProperty(job => job.NextRunAt, (DateTimeOffset?)null)
                    .SetProperty(job => job.SchedulerJobId, (string?)null)
                    .SetProperty(job => job.ExecutionLeaseId, (Guid?)null)
                    .SetProperty(job => job.ExecutionLeaseAt, (DateTimeOffset?)null)
                    .SetProperty(job => job.UpdatedAt, DateTimeOffset.UtcNow)
                    .SetProperty(job => job.Version, job => job.Version + 1), cancellationToken);
            if (updated != 1)
            {
                run.Status = "Interrupted";
                run.ErrorSummary = "The execution lease expired before the run outcome could be applied.";
                logger.LogWarning("Could not persist completion for one-time scheduled job {JobId}: its lease was no longer current.", persistedJob.Id);
            }
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        persistedJob.LastRunAt = completedAt;
        persistedJob.LastRunSucceeded = succeeded;
        persistedJob.LastRunError = error;
        if (string.Equals(persistedJob.ScheduleType, "once", StringComparison.OrdinalIgnoreCase))
        {
            persistedJob.Enabled = false;
            persistedJob.NextRunAt = null;
            persistedJob.SchedulerJobId = null;
            persistedJob.ExecutionLeaseId = null;
            persistedJob.ExecutionLeaseAt = null;
        }
        else if (ScheduledJobTimeZones.TryGet(persistedJob.TimeZoneId, out var timeZone))
        {
            try
            {
                persistedJob.NextRunAt = Cronos.CronExpression.Parse(persistedJob.Schedule, Cronos.CronFormat.IncludeSeconds)
                    .GetNextOccurrence(completedAt, timeZone);
            }
            catch (Cronos.CronFormatException exception)
            {
                logger.LogError(exception, "Disabling scheduled Builder job {JobId} with an invalid cron expression after its action completed.", persistedJob.Id);
                persistedJob.Enabled = false;
                persistedJob.SchedulerJobId = null;
                persistedJob.NextRunAt = null;
            }
        }
        persistedJob.UpdatedAt = DateTimeOffset.UtcNow;
        persistedJob.Version++;
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class PlatformScheduledActionHandler(PlatformActionDispatcher dispatcher) : IScheduledJobActionHandler
{
    public string ActionType => "event.audit";

    public Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(new PlatformEvent(Guid.CreateVersion7(), context.TenantId,
            context.ActionType,
            context.Payload.GetRawText(), context.TriggeredAtUtc), cancellationToken);
}

public sealed class ScheduledNotificationActionHandler(PlatformActionDispatcher dispatcher) : IScheduledJobActionHandler
{
    public string ActionType => "notification.create";

    public Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(new PlatformEvent(Guid.CreateVersion7(), context.TenantId,
            context.ActionType, context.Payload.GetRawText(), context.TriggeredAtUtc), cancellationToken);
}

public sealed class ScheduledWorkflowActionHandler(TenantWorkflowRuntimeService workflows) : IScheduledJobActionHandler
{
    public string ActionType => "workflow.start";

    public async Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken)
    {
        if (!context.Payload.TryGetProperty("workflowId", out var workflowValue) || !workflowValue.TryGetGuid(out var workflowId) ||
            !context.Payload.TryGetProperty("recordId", out var recordValue) || !recordValue.TryGetGuid(out var recordId))
            throw new InvalidOperationException("Workflow actions require valid workflowId and recordId values.");
        await workflows.StartScheduled(new StartWorkflowRequest(context.TenantId, workflowId, recordId), cancellationToken);
    }
}

public sealed class ScheduledReportActionHandler(
    BuilderDbContext db,
    DynamicQueryService query,
    ScheduledReportArtifactStore artifacts,
    IMailKitService mail,
    ILogger<ScheduledReportActionHandler> logger) : IScheduledJobActionHandler
{
    private const int MaximumExportRows = 5000;
    private const int MaximumExportCharacters = 10_000_000;
    public string ActionType => "report.generate";

    public async Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken)
    {
        var reportKey = context.Payload.TryGetProperty("reportKey", out var keyValue) && keyValue.ValueKind == JsonValueKind.String
            ? keyValue.GetString()?.Trim() : null;
        var reports = db.Reports.AsNoTracking().Where(x => x.TenantId == context.TenantId && x.ApplicationId == context.ApplicationId);
        if (!string.IsNullOrWhiteSpace(reportKey)) reports = reports.Where(x => x.Key == reportKey);
        var selectedReports = await reports.OrderBy(x => x.Name).Take(100).ToListAsync(cancellationToken);
        if (selectedReports.Count == 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(reportKey)
                ? "There are no reports in this application to generate."
                : $"Report '{reportKey}' was not found in this application.");

        var csv = new StringBuilder("Report key,Record ID,Created at,Data JSON\r\n");
        var exportedRows = 0;
        var systemUser = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, BuilderRoleNames.SystemAdmin)], "scheduled-job"));
        foreach (var report in selectedReports)
        {
            var definition = ReportDefinitionService.Parse(report.DefinitionJson);
            var fields = await db.Fields.AsNoTracking().Where(x => x.TenantId == context.TenantId && x.ObjectId == report.ObjectId)
                .ToListAsync(cancellationToken);
            ReportDefinitionService.ValidateFields(definition, fields);
            var pageSize = 200;
            var firstPage = await query.Query(new DynamicQueryRequest(context.TenantId, report.ObjectId,
                definition.Filters, definition.SortField, definition.Descending, 1, pageSize), cancellationToken, systemUser);
            var rowLimit = Math.Min(firstPage.Total, MaximumExportRows - exportedRows);
            var reportRowsWritten = 0;
            for (var page = 1; page <= (rowLimit + pageSize - 1) / pageSize; page++)
            {
                var result = page == 1 ? firstPage : await query.Query(new DynamicQueryRequest(context.TenantId,
                    report.ObjectId, definition.Filters, definition.SortField, definition.Descending, page, pageSize), cancellationToken, systemUser);
                foreach (var record in result.Items.Take(rowLimit - reportRowsWritten))
                {
                    csv.Append(Csv(report.Key)).Append(',').Append(Csv(record.Id.ToString("D"))).Append(',')
                        .Append(Csv(record.CreatedAt.ToString("O"))).Append(',').Append(Csv(record.DataJson)).Append("\r\n");
                    exportedRows++;
                    reportRowsWritten++;
                    if (csv.Length > MaximumExportCharacters)
                        throw new InvalidOperationException("Scheduled CSV exceeded the 10 MB export limit.");
                }
                if (exportedRows >= MaximumExportRows) break;
            }
            logger.LogInformation("Scheduled report {ReportId} ({ReportName}) queried {RowCount} rows for job {JobId}.",
                report.Id, report.Name, reportRowsWritten, context.JobId);
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        await artifacts.SaveLatestAsync(context.JobId, bytes, cancellationToken);
        logger.LogInformation("Saved scheduled report CSV for job {JobId} with {RowCount} rows.", context.JobId, exportedRows);

        if (context.Payload.TryGetProperty("email", out var email))
        {
            var recipient = email.GetProperty("to").GetString()!;
            var subject = email.TryGetProperty("subject", out var subjectValue) && subjectValue.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(subjectValue.GetString())
                ? subjectValue.GetString()! : $"Scheduled report: {context.JobName}";
            var body = email.TryGetProperty("body", out var bodyValue) && bodyValue.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(bodyValue.GetString())
                ? bodyValue.GetString()! : "The scheduled report is attached as a CSV file.";
            var bodyBuilder = new BodyBuilder { TextBody = body };
            bodyBuilder.Attachments.Add($"{SafeFileName(context.JobName)}-{context.TriggeredAtUtc:yyyyMMdd-HHmmss}.csv",
                bytes, ContentType.Parse("text/csv"));
            if (bodyBuilder.ToMessageBody() is not Multipart multipart ||
                !await mail.SendWithAttachmentsAsync(context.TenantId, new MailData(recipient, subject, body), multipart, cancellationToken))
                throw new InvalidOperationException("The tenant SMTP configuration is missing or could not send the scheduled report.");
            logger.LogInformation("Emailed scheduled report for job {JobId} to {Recipient}.", context.JobId, recipient);
        }
    }

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var safe = new string(value.Select(character => invalid.Contains(character) ? '-' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "scheduled-report" : safe;
    }
}

public sealed class ScheduledEmailActionHandler(IMailKitService mail) : IScheduledJobActionHandler
{
    public string ActionType => "email.send";

    public async Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken)
    {
        var recipients = ReadRecipients(context.Payload);
        var subject = RequiredString(context.Payload, "subject");
        var body = RequiredString(context.Payload, "body");
        var isHtml = context.Payload.TryGetProperty("isHtml", out var html) && html.ValueKind == JsonValueKind.True;
        if (!await mail.SendAsync(context.TenantId, new MailData(recipients[0], subject, body) { Recipients = recipients }, cancellationToken, isHtml))
            throw new InvalidOperationException("The tenant SMTP configuration is missing or could not send the scheduled email.");
    }

    private static IReadOnlyList<string> ReadRecipients(JsonElement payload)
    {
        if (!payload.TryGetProperty("to", out var value))
            throw new InvalidOperationException("Scheduled action payload requires 'to'.");
        var recipients = value.ValueKind switch
        {
            JsonValueKind.String => new[] { value.GetString()?.Trim() ?? string.Empty },
            JsonValueKind.Array => value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()?.Trim() ?? string.Empty).ToArray(),
            _ => Array.Empty<string>()
        };
        if (recipients.Length is < 1 or > 25 || recipients.Any(recipient => string.IsNullOrWhiteSpace(recipient) || recipient.Length > 254 ||
                !MailAddress.TryCreate(recipient, out var address) || !string.Equals(address.Address, recipient, StringComparison.OrdinalIgnoreCase) ||
                recipient.IndexOfAny(['\r', '\n']) >= 0) ||
            recipients.Distinct(StringComparer.OrdinalIgnoreCase).Count() != recipients.Length)
            throw new InvalidOperationException("Scheduled email actions require 1 to 25 unique recipients.");
        return recipients;
    }

    internal static string RequiredString(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new InvalidOperationException($"Scheduled action payload requires '{name}'.");
}

public sealed class ScheduledApiOptions
{
    public string[] AllowedHosts { get; set; } = [];
    public int MaximumResponseBytes { get; set; } = 1_000_000;
}

public sealed class ScheduledApiActionHandler(
    IHttpClientFactory clients,
    IOptions<ScheduledApiOptions> options,
    ILogger<ScheduledApiActionHandler> logger) : IScheduledJobActionHandler
{
    private static readonly HashSet<string> AllowedMethods = ["GET", "POST", "PUT", "PATCH", "DELETE"];
    public string ActionType => "http.request";

    public async Task ExecuteAsync(ScheduledJobActionContext context, CancellationToken cancellationToken)
    {
        var rawUrl = ScheduledEmailActionHandler.RequiredString(context.Payload, "url");

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.UserInfo) || IPAddress.TryParse(uri.Host, out _))
            throw new InvalidOperationException("Scheduled API calls require an HTTPS URL with a DNS hostname and no embedded credentials.");

        var destinationHost = uri.IdnHost.TrimEnd('.');
        if (!options.Value.AllowedHosts.Any(host => string.Equals(host.Trim().TrimEnd('.'), destinationHost, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"The scheduled API host '{destinationHost}' is not listed in ScheduledJobs:Api:AllowedHosts.");
        if (!await PublicOutboundSockets.HasPublicAddressAsync(destinationHost, cancellationToken))
            throw new InvalidOperationException("Scheduled API hosts must resolve to a public network address.");

        var method = ScheduledEmailActionHandler.RequiredString(context.Payload, "method").ToUpperInvariant();

        if (!AllowedMethods.Contains(method)) throw new InvalidOperationException("The scheduled API method is not supported.");

        using var request = new HttpRequestMessage(new HttpMethod(method), uri);

        if (context.Payload.TryGetProperty("body", out var body) && body.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
            request.Content = new StringContent(body.ValueKind == JsonValueKind.String ? body.GetString()! : body.GetRawText(), Encoding.UTF8, "application/json");

        using var response = await clients.CreateClient("builders-public-outbound")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if ((int)response.StatusCode is >= 300 and < 400)
            throw new InvalidOperationException("Scheduled API calls do not follow redirects; configure the final HTTPS endpoint directly.");
        if ((long?)response.Content.Headers.ContentLength > options.Value.MaximumResponseBytes)
            throw new InvalidOperationException("The scheduled API response exceeded the configured size limit.");
        response.EnsureSuccessStatusCode();
        logger.LogInformation("Scheduled API call completed with HTTP {StatusCode} for job {JobId}.", (int)response.StatusCode, context.JobId);
    }
}
