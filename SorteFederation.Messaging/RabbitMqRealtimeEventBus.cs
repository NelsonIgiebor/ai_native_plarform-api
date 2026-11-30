using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace SorteFederation.Messaging;

public sealed class RabbitMqRealtimeEventBus(IConnection connection, ILogger<RabbitMqRealtimeEventBus> logger) : IRealtimeEventBus, IAsyncDisposable
{
    // Keep the established platform exchange and queue names so deployments can
    // switch implementations without losing messages already in RabbitMQ.
    public const string ExchangeName = "antsoft.realtime.events";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { MaxDepth = 32 };
    private readonly SemaphoreSlim publishGate = new(1, 1);
    private IChannel? publisher;
    public async Task PublishAsync(RealtimeEvent message, CancellationToken cancellationToken = default)
    {
        Validate(message); var payload = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
        if (payload.Length > 65536) throw new ArgumentException("Realtime events are limited to 64 KiB.");
        if (!await publishGate.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken)) throw new TimeoutException("Publisher capacity reached.");
        try
        {
            if (publisher is null || !publisher.IsOpen)
            {
                if (publisher is not null) await publisher.DisposeAsync();
                publisher = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
                await publisher.ExchangeDeclareAsync(ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);
            }
            await publisher.BasicPublishAsync(ExchangeName, $"tenant.{message.TenantId:N}.{message.EventName.ToLowerInvariant()}", mandatory: true,
                basicProperties: new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = message.EventId.ToString() }, body: payload, cancellationToken: cancellationToken);
        }
        finally { publishGate.Release(); }
    }
    private static void Validate(RealtimeEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.SchemaVersion != 1 || message.EventId == Guid.Empty || message.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(message.EventName) || message.EventName.Length > 100 ||
            message.EventName.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') || message.UserId is not null && (!Guid.TryParse(message.UserId, out var user) || user == Guid.Empty))
            throw new ArgumentException("Invalid versioned, tenant-scoped realtime event.");
    }
    public async Task SubscribeAsync(string subscriberName, Func<RealtimeEvent, CancellationToken, Task> handler, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberName); ArgumentNullException.ThrowIfNull(handler);
        if (subscriberName.Length > 80 || subscriberName.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_')) throw new ArgumentException("Invalid subscriber name.");

        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);

        await channel.ExchangeDeclareAsync(ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: cancellationToken);

        var queue = $"antsoft.realtime.{subscriberName}"; var quarantine = queue + ".quarantine";

        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(quarantine, durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);

        await channel.QueueBindAsync(queue, ExchangeName, "tenant.#", cancellationToken: cancellationToken);

        await channel.BasicQosAsync(0, 16, global: false, cancellationToken: cancellationToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                if (delivery.Body.Length > 65536) throw new ArgumentException("Event limit exceeded.");
                var message = JsonSerializer.Deserialize<RealtimeEvent>(delivery.Body.Span, JsonOptions) ?? throw new JsonException(); Validate(message);
                await handler(message, cancellationToken); await channel.BasicAckAsync(delivery.DeliveryTag, false, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (delivery.Redelivered || ex is JsonException or ArgumentException)
                {
                    // Confirm quarantine storage before acknowledging the original;
                    // retain the existing durable subscription queue and its messages.
                    try
                    {
                        await channel.BasicPublishAsync("", quarantine, true, new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = delivery.BasicProperties.MessageId }, delivery.Body, cancellationToken);
                        await channel.BasicAckAsync(delivery.DeliveryTag, false, cancellationToken);
                    }
                    catch (Exception) { await channel.BasicNackAsync(delivery.DeliveryTag, false, true, cancellationToken); }
                    logger.LogWarning("Realtime message moved to quarantine for subscriber {Subscriber}.", subscriberName);
                }
                else { await channel.BasicNackAsync(delivery.DeliveryTag, false, true, cancellationToken); logger.LogWarning("Realtime handler failed; event will be retried for {Subscriber}.", subscriberName); }
            }
        };
        await channel.BasicConsumeAsync(queue, false, consumer, cancellationToken); await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (publisher is not null) await publisher.DisposeAsync(); publishGate.Dispose();
    }

}
