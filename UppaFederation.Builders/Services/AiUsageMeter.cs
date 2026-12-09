using System.Security.Claims;
using UppaFederation.Builders.Data.Domain;
using Microsoft.EntityFrameworkCore;

namespace UppaFederation.Builders.Services;

public sealed record AiUsageReservation(Guid TenantId, DateOnly PeriodStart, long ReservedTokens);

public sealed class AiQuotaExceededException(string message) : InvalidOperationException(message);

/// <summary>
/// Tracks and reserves AI usage for tenants.
/// </summary>
/// <param name="db">The database context used to manage usage periods and records.</param>
/// <param name="accessor">The HTTP context accessor used to identify the current user.</param>
public sealed class AiUsageMeter(BuilderDbContext db, IHttpContextAccessor accessor)
{
    /// <summary>
    /// Reserves the estimated AI usage for the tenant's current monthly period.
    /// </summary>
    /// <param name="policy">The resolved AI usage policy for the tenant.</param>
    /// <param name="inputEstimate">The estimated number of input tokens.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>A reservation containing the tenant, period, and reserved token count.</returns>
    /// <exception cref="AiQuotaExceededException">Thrown when the tenant has reached its monthly AI token or request limit.</exception>
    public async Task<AiUsageReservation> ReserveAsync(ResolvedAiPolicy policy, long inputEstimate, CancellationToken token)
    {
        var periodStart = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var reserved = checked(Math.Max(0, inputEstimate) + policy.MaxOutputTokens);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO builders."AiUsagePeriods" ("Id", "TenantId", "PeriodStart", "UsedTokens", "Requests", "ReservedTokens", "ReservedRequests", "UpdatedAt")
            VALUES ({Guid.CreateVersion7()}, {policy.TenantId}, {periodStart}, 0, 0, 0, 0, {DateTimeOffset.UtcNow})
            ON CONFLICT ("TenantId", "PeriodStart") DO NOTHING
            """, token);

        var updated = await db.AiUsagePeriods.Where(x => x.TenantId == policy.TenantId && x.PeriodStart == periodStart)
            .Where(x => policy.MonthlyTokenLimit == 0 || x.UsedTokens + x.ReservedTokens + reserved <= policy.MonthlyTokenLimit)
            .Where(x => policy.MonthlyRequestLimit == 0 || x.Requests + x.ReservedRequests + 1 <= policy.MonthlyRequestLimit)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.ReservedTokens, x => x.ReservedTokens + reserved)
                .SetProperty(x => x.ReservedRequests, x => x.ReservedRequests + 1)
                .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), token);
        if (updated != 1) throw new AiQuotaExceededException("This tenant has reached its AI usage limit for the current month.");
        return new AiUsageReservation(policy.TenantId, periodStart, reserved);
    }

    /// <summary>
    /// Records AI usage and settles the associated quota reservation.
    /// </summary>
    /// <remarks>Negative token counts and durations are normalized to zero. Retries use a stable request
    /// identifier to prevent usage from being recorded more than once.</remarks>
    /// <param name="policy">The resolved AI policy containing the tenant context.</param>
    /// <param name="reservation">The quota reservation to settle, or null when no reservation exists.</param>
    /// <param name="applicationId">The application identifier associated with the usage.</param>
    /// <param name="feature">The feature that made the AI request.</param>
    /// <param name="provider">The AI provider that handled the request.</param>
    /// <param name="model">The AI model used by the request.</param>
    /// <param name="inputTokens">The number of input tokens used.</param>
    /// <param name="outputTokens">The number of output tokens generated.</param>
    /// <param name="estimated">true if the token usage is estimated; otherwise, false.</param>
    /// <param name="outcome">The outcome of the AI request.</param>
    /// <param name="failureCode">The failure code when the request failed, or null.</param>
    /// <param name="durationMilliseconds">The request duration in milliseconds.</param>
    /// <param name="token">The cancellation token for the operation.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">The quota reservation could not be settled.</exception>
    public async Task RecordAsync(ResolvedAiPolicy policy, AiUsageReservation? reservation, Guid? applicationId,
        string feature, string provider, string model, long inputTokens, long outputTokens, bool estimated, string outcome,
        string? failureCode, long durationMilliseconds, CancellationToken token)
    {
        var normalizedInput = Math.Max(0, inputTokens);
        var normalizedOutput = Math.Max(0, outputTokens);
        var usedTokens = checked(normalizedInput + normalizedOutput);
        var requestId = Guid.CreateVersion7();
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            // Retries must not retain entities from a failed/rolled-back attempt.
            db.ChangeTracker.Clear();

            // A connection can fail while CommitAsync is returning even though the
            // transaction reached PostgreSQL. This stable request id makes retries
            // idempotent and prevents the quota reservation being charged twice.
            if (await db.AiUsage.AsNoTracking().AnyAsync(x => x.RequestId == requestId, token)) return;

            await using var transaction = await db.Database.BeginTransactionAsync(token);
            if (reservation is not null)
            {
                var updated = await db.AiUsagePeriods.Where(x => x.TenantId == reservation.TenantId && x.PeriodStart == reservation.PeriodStart &&
                        x.ReservedTokens >= reservation.ReservedTokens && x.ReservedRequests > 0)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(x => x.ReservedTokens, x => x.ReservedTokens - reservation.ReservedTokens)
                        .SetProperty(x => x.ReservedRequests, x => x.ReservedRequests - 1)
                        .SetProperty(x => x.UsedTokens, x => x.UsedTokens + usedTokens)
                        .SetProperty(x => x.Requests, x => x.Requests + 1)
                        .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), token);
                if (updated != 1) throw new InvalidOperationException("AI usage reservation could not be settled.");
            }

            var userId = accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? accessor.HttpContext?.User.FindFirstValue("sub");
            db.AiUsage.Add(new BuilderAiUsage
            {
                TenantId = policy.TenantId,
                ApplicationId = applicationId,
                UserId = userId,
                Feature = feature,
                Provider = provider,
                Model = model,
                InputTokens = normalizedInput,
                OutputTokens = normalizedOutput,
                IsEstimated = estimated,
                Outcome = outcome,
                FailureCode = failureCode,
                DurationMilliseconds = Math.Max(0, durationMilliseconds),
                RequestId = requestId
            });
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        });
    }

    /// <summary>
    /// Estimates the number of tokens in a text string.
    /// </summary>
    /// <remarks>The estimate uses an average of 3.5 characters per token and rounds up to the nearest
    /// integer.</remarks>
    /// <param name="text">The text for which to estimate the token count.</param>
    /// <returns>The estimated token count.</returns>
    public static long EstimateTokens(string text) => (long)Math.Ceiling(text.Length / 3.5d);
}
