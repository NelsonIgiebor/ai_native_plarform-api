namespace SorteFederation.Realtime.Services;

public sealed class RealtimeEventForwarder(
    IServiceProvider services,
    IHubContext<RealtimeHub> hub,
    ILogger<RealtimeEventForwarder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Broker outages should pause event forwarding, not prevent the
                // realtime HTTP/WebSocket service from starting.
                var eventBus = services.GetRequiredService<IRealtimeEventBus>();
                await eventBus.SubscribeAsync("signalr-gateway", async (message, token) =>
                {
                    if (!message.UserFacing) return;
                    if (message.TenantId == Guid.Empty)
                    {
                        logger.LogWarning("Ignoring user-facing realtime event {EventId} without a tenant.", message.EventId);
                        return;
                    }

                    if (!string.IsNullOrWhiteSpace(message.UserId))
                        await hub.Clients.Group(RealtimeHub.TenantUserGroup(message.TenantId, message.UserId))
                            .SendAsync("RealtimeEvent", message, token);
                    else
                        await hub.Clients.Group(RealtimeHub.TenantGroup(message.TenantId))
                            .SendAsync("RealtimeEvent", message, token);
                }, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Realtime event subscription disconnected; reconnecting shortly.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
