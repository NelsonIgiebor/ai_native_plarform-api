using System.Text;
using System.Text.Json;
using Cronos;
using SorteFederation.Builders.Contracts;
using SorteFederation.Builders.Data;
using SorteFederation.Builders.Data.Domain;
using SorteFederation.Builders.Services;

namespace SorteFederation.Builders.Endpoints;

public sealed class ScheduledJobsEndpoints : IAppEndPoints
{
    public void MapEndpoint(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/applications/{applicationId:guid}/scheduled-jobs")
            .RequireAuthorization().WithTags("Scheduled Jobs");

        group.MapGet("", async (Guid applicationId, Guid tenantId, BuilderDbContext db,
            IHttpContextAccessor accessor, CancellationToken token) =>
        {
            var app = await FindEditableApplication(db, applicationId, tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var jobs = await db.ScheduledJobs.AsNoTracking()
                .Where(x => x.ApplicationId == applicationId && x.TenantId == tenantId)
                .OrderByDescending(x => x.UpdatedAt)
                .Select(x => new { x.Id, x.TenantId, x.ApplicationId, x.Key, x.Schedule, x.ScheduleType,
                    x.RunAt, x.TimeZoneId, x.ActionType, x.ActionJson, x.Enabled, x.LastRunAt,
                    x.LastRunSucceeded, x.LastRunError, x.NextRunAt, x.CreatedAt, x.UpdatedAt })
                .ToListAsync(token);
            return Results.Ok(jobs);
        });

        group.MapGet("/templates", async (Guid applicationId, Guid tenantId, BuilderDbContext db,
            IHttpContextAccessor accessor, CancellationToken token) =>
        {
            var app = await FindEditableApplication(db, applicationId, tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var templates = await db.Templates.AsNoTracking()
                .Where(x => x.IsBuiltIn && x.Category.StartsWith("Job Schedule:"))
                .OrderBy(x => x.Category).ThenBy(x => x.Name)
                .Select(x => new { x.Id, x.Key, x.Name, x.Description,
                    Category = x.Category.Substring("Job Schedule: ".Length), x.ManifestJson })
                .ToListAsync(token);
            return Results.Ok(templates);
        });

        group.MapGet("/{jobId:guid}/latest-report", async (Guid applicationId, Guid jobId, Guid tenantId,
            BuilderDbContext db, IHttpContextAccessor accessor, ScheduledReportArtifactStore artifacts,
            CancellationToken token) =>
        {
            var app = await FindEditableApplication(db, applicationId, tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var job = await db.ScheduledJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == jobId &&
                x.ApplicationId == applicationId && x.TenantId == tenantId && x.ActionType == "report.generate", token);
            if (job is null) return Results.NotFound();
            var path = artifacts.GetLatestPath(jobId);
            return path is null
                ? Results.NotFound("No report export has been generated for this schedule yet.")
                : Results.File(path, "text/csv; charset=utf-8", $"{job.Key}-latest.csv");
        });

        group.MapPost("", async (Guid applicationId, CreateScheduledJobRequest request, BuilderDbContext db,
            IHttpContextAccessor accessor, TenantRuntimeContextFactory runtimeFactory,
            ScheduledJobRegistrationService registration, CancellationToken token) =>
        {
            if (request.ApplicationId != applicationId) return Results.BadRequest("Application id mismatch.");
            var app = await FindEditableApplication(db, applicationId, request.TenantId, token);
            if (app is null) return Results.NotFound("Application not found.");
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            if (string.IsNullOrWhiteSpace(request.Key) || request.Key.Trim().Length > 120)
                return Results.BadRequest("Enter a job name up to 120 characters.");
            var key = request.Key.Trim();
            if (await db.ScheduledJobs.AnyAsync(x => x.TenantId == request.TenantId &&
                x.ApplicationId == applicationId && x.Key == key, token))
                return Results.Conflict("A scheduled job with this name already exists in the application.");

            var scheduleType = (request.ScheduleType ?? "recurring").Trim().ToLowerInvariant();
            if (scheduleType is not ("once" or "recurring"))
                return Results.BadRequest("Choose a one-time or recurring schedule.");
            if (!ScheduledJobTimeZones.TryGet(request.TimeZoneId, out _))
                return Results.BadRequest("Choose a valid time zone.");

            DateTimeOffset? runAt = null;
            if (scheduleType == "once")
            {
                if (request.LocalRunAt is null) return Results.BadRequest("Choose the date and time for this one-time schedule.");
                try { runAt = ConvertLocalTimeToUtc(request.LocalRunAt.Value, request.TimeZoneId); }
                catch (ArgumentException exception) { return Results.BadRequest(exception.Message); }
                if (runAt <= DateTimeOffset.UtcNow) return Results.BadRequest("Choose a future date and time.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(request.Schedule) || request.Schedule.Length > 200)
                    return Results.BadRequest("Enter a recurring schedule using six cron fields.");
                try { _ = ScheduledJobRegistrationService.ToHangfireCron(request.Schedule.Trim()); }
                catch (ArgumentException exception) { return Results.BadRequest(exception.Message); }
                catch (CronFormatException) { return Results.BadRequest("Use a valid six-field cron schedule with seconds set to 0."); }
            }

            if (!ScheduledJobDefinitionValidator.IsSupportedAction(request.ActionType)) return Results.BadRequest("Choose a supported action type.");
            if (string.IsNullOrWhiteSpace(request.ActionJson) || Encoding.UTF8.GetByteCount(request.ActionJson) > 100_000)
                return Results.BadRequest("Action details are required and must be no larger than 100 KB.");
            string actionJson;
            try
            {
                using var action = JsonDocument.Parse(request.ActionJson);
                if (action.RootElement.ValueKind != JsonValueKind.Object) return Results.BadRequest("Action details must be a JSON object.");
                if (!ScheduledJobDefinitionValidator.IsValidAction(request.ActionType, action.RootElement, out var actionError)) return Results.BadRequest(actionError);
                if (request.ActionType == "workflow.start")
                {
                    var workflowId = Guid.Parse(action.RootElement.GetProperty("workflowId").GetString()!);
                    var recordId = Guid.Parse(action.RootElement.GetProperty("recordId").GetString()!);
                    var workflow = await db.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == workflowId &&
                        x.TenantId == request.TenantId && x.ApplicationId == applicationId &&
                        x.Status == DefinitionStatus.Published, token);
                    if (workflow is null) return Results.BadRequest("Scheduled workflow starts require a published workflow in this application.");
                    await using var runtime = await runtimeFactory.CreateAsync(request.TenantId, token);
                    var record = await runtime.Records.AsNoTracking().SingleOrDefaultAsync(x => x.Id == recordId &&
                        x.TenantId == request.TenantId, token);
                    if (record is null || !await db.Objects.AnyAsync(x => x.Id == record.ObjectId &&
                        x.TenantId == request.TenantId && x.ApplicationId == applicationId, token))
                        return Results.BadRequest("The scheduled workflow record must belong to this application.");
                }
                actionJson = action.RootElement.GetRawText();
            }
            catch (JsonException) { return Results.BadRequest("Action details must be valid JSON."); }

            var job = new BuilderScheduledJob
            {
                TenantId = request.TenantId,
                ApplicationId = applicationId,
                Key = key,
                Schedule = scheduleType == "once" ? "once" : request.Schedule.Trim(),
                ScheduleType = scheduleType,
                RunAt = runAt,
                TimeZoneId = request.TimeZoneId,
                ActionType = request.ActionType,
                ActionJson = actionJson,
                Enabled = true
            };
            db.ScheduledJobs.Add(job);
            await db.SaveChangesAsync(token);
            try { await registration.RegisterAsync(db, job, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                try { await registration.RemoveAsync(db, job, token); }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // A stale scheduler entry is harmless: its executor reloads the
                    // database row and skips the now-deleted/disabled job.
                }
                db.ScheduledJobs.Remove(job);
                await db.SaveChangesAsync(token);
                return Results.Problem("The job could not be registered with the durable scheduler.", statusCode: 503);
            }
            return Results.Created($"/api/v1/applications/{applicationId}/scheduled-jobs/{job.Id}",
                new { job.Id, job.TenantId, job.ApplicationId, job.Key, job.Schedule, job.ScheduleType,
                    job.RunAt, job.TimeZoneId, job.ActionType, job.ActionJson, job.Enabled, job.LastRunAt,
                    job.LastRunSucceeded, job.LastRunError, job.NextRunAt });
        });

        group.MapPatch("/{jobId:guid}/enabled", async (Guid applicationId, Guid jobId,
            SetScheduledJobEnabledRequest request, BuilderDbContext db, IHttpContextAccessor accessor,
            ScheduledJobRegistrationService registration, ILogger<ScheduledJobsEndpoints> logger,
            CancellationToken token) =>
        {
            var app = await FindEditableApplication(db, applicationId, request.TenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var job = await db.ScheduledJobs.SingleOrDefaultAsync(x => x.Id == jobId &&
                x.ApplicationId == applicationId && x.TenantId == request.TenantId, token);
            if (job is null) return Results.NotFound();
            if (request.Enabled && string.Equals(job.ScheduleType, "once", StringComparison.OrdinalIgnoreCase) &&
                job.RunAt <= DateTimeOffset.UtcNow)
                return Results.BadRequest("This one-time schedule has passed. Create a new one-time schedule instead.");
            job.Enabled = request.Enabled;
            try
            {
                if (request.Enabled) await registration.RegisterAsync(db, job, token);
                else await registration.RemoveAsync(db, job, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                // Keep provider/connection details in server logs; never return them to callers.
                logger.LogError(exception, "Could not update scheduled job {JobId} registration.", job.Id);
                if (request.Enabled)
                {
                    job.Enabled = false;
                    await db.SaveChangesAsync(token);
                }
                return Results.Problem("The scheduler could not be updated. Please retry shortly.", statusCode: 503);
            }
            return Results.Ok(new { job.Id, job.Enabled, job.NextRunAt });
        });

        group.MapDelete("/{jobId:guid}", async (Guid applicationId, Guid jobId, Guid tenantId,
            BuilderDbContext db, IHttpContextAccessor accessor, ScheduledJobRegistrationService registration,
            CancellationToken token) =>
        {
            var app = await FindEditableApplication(db, applicationId, tenantId, token);
            if (app is null) return Results.NotFound();
            if (!ApplicationEditingPolicy.CanEdit(accessor.HttpContext?.User ?? new(), app)) return Results.Forbid();
            var job = await db.ScheduledJobs.SingleOrDefaultAsync(x => x.Id == jobId &&
                x.ApplicationId == applicationId && x.TenantId == tenantId, token);
            if (job is null) return Results.NotFound();
            await registration.RemoveAsync(db, job, token);
            db.ScheduledJobs.Remove(job);
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });
    }

    private static Task<BuilderApplication?> FindEditableApplication(BuilderDbContext db, Guid applicationId,
        Guid tenantId, CancellationToken token) => db.Applications.AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == applicationId && x.TenantId == tenantId, token);

    private static DateTimeOffset ConvertLocalTimeToUtc(DateTime localDateTime, string timeZoneId)
    {
        if (!ScheduledJobTimeZones.TryGet(timeZoneId, out var zone))
            throw new ArgumentException("Choose a valid time zone.", nameof(timeZoneId));
        var local = DateTime.SpecifyKind(localDateTime, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
            throw new ArgumentException("That local time does not exist because the clocks move forward. Choose another time.", nameof(localDateTime));
        var offsets = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local) : [zone.GetUtcOffset(local)];
        return offsets.Select(offset => new DateTimeOffset(local, offset).ToUniversalTime()).Min();
    }
}

public sealed record SetScheduledJobEnabledRequest(Guid TenantId, bool Enabled);
