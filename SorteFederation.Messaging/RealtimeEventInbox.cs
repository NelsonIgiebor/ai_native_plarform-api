using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace SorteFederation.Messaging;

public sealed class RealtimeEventInbox(IServiceProvider services, IServiceScopeFactory scopes, ILogger<RealtimeEventInbox> logger, string subscriberName, IMessageInboxProcessor? processor = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Resolve lazily so an unavailable broker does not fail host startup.
                // A failed singleton factory can be retried on the next loop.
                var eventBus = services.GetRequiredService<IRealtimeEventBus>();
                await eventBus.SubscribeAsync(subscriberName, async (message, ct) =>
                {
                    if (processor is not null) { await processor.ProcessAsync(subscriberName, message, ct); return; }
                    await using var scope = scopes.CreateAsyncScope();
                    foreach (var handler in scope.ServiceProvider.GetServices<IRealtimeEventHandler>()) await handler.HandleAsync(message, ct);
                }, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { logger.LogWarning("Messaging subscription {Subscriber} disconnected; reconnecting.", subscriberName); }
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
    }
}
