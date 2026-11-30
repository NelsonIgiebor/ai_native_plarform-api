using SorteFederation.DesignerStudio.Data;
using SorteFederation.DesignerStudio.Data.Entities;
using SorteFederation.Shared.TemplateCatalog;

namespace SorteFederation.DesignerStudio.Services;

/// <summary>Periodically replays published releases so Builder recovers after downtime or broker outages.</summary>
public sealed class PublishedTemplateCatalogReplayService(
    IServiceScopeFactory scopeFactory,
    ILogger<PublishedTemplateCatalogReplayService> logger) : BackgroundService
{
    private readonly HashSet<Guid> confirmedReleaseIds = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<DesignerStudioDbContext>();
                var eventBus = scope.ServiceProvider.GetRequiredService<ITemplateCatalogEventBus>();
                var releases = await db.TemplatePackageReleases.AsNoTracking()
                    .Where(x => x.Status == TemplateReleaseStatus.Published)
                    .Include(x => x.TemplatePackage)
                    .ToListAsync(stoppingToken);

                var pendingReleases = releases
                    .Where(release => !confirmedReleaseIds.Contains(release.Id))
                    .OrderBy(x => x.PublishedAt)
                    .ThenBy(x => x.TemplatePackage.Key)
                    .ToArray();
                foreach (var release in pendingReleases)
                {
                    var template = release.TemplatePackage;
                    await eventBus.PublishAsync(new TemplateReleasePublishedEvent(
                        template.Id,
                        template.Key,
                        template.Name,
                        template.Category,
                        template.Description,
                        release.Id,
                        release.Version,
                        release.PublishedAt ?? DateTimeOffset.UtcNow,
                        release.ManifestJson), stoppingToken);
                    confirmedReleaseIds.Add(release.Id);
                }

                if (pendingReleases.Length > 0)
                    logger.LogInformation("Replayed {ReleaseCount} published Designer Studio releases to the template catalog.", pendingReleases.Length);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Could not replay the published template catalog; retrying shortly.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken)) return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
