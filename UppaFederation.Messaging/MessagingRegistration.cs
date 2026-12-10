using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace UppaFederation.Messaging;

public static class MessagingRegistration
{
    public static TBuilder AddPlatformMessaging<TBuilder>(
        this TBuilder builder,
        string subscriber,
        bool startRealtimeInbox = true)
        where TBuilder : IHostApplicationBuilder
    {
        builder.AddRabbitMQClient("messaging", settings => settings.DisableHealthChecks = true,
            factory => factory.RequestedConnectionTimeout = TimeSpan.FromSeconds(3));
        builder.Services.TryAddSingleton<IRealtimeEventBus, RabbitMqRealtimeEventBus>();
        builder.Services.TryAddSingleton<UppaFederation.Shared.TemplateCatalog.ITemplateCatalogEventBus,
            RabbitMqTemplateCatalogEventBus>();
        if (startRealtimeInbox)
        {
            builder.Services.AddSingleton<IHostedService>(sp => Enabled(sp)
                ? ActivatorUtilities.CreateInstance<RealtimeEventInbox>(sp, subscriber)
                : new IdleService());
        }
        return builder;
    }

    public static IServiceCollection AddTemplateCatalogEventBus(this IServiceCollection services)
    {
        services.TryAddSingleton<UppaFederation.Shared.TemplateCatalog.ITemplateCatalogEventBus,
            RabbitMqTemplateCatalogEventBus>();
        return services;
    }

    public static IServiceCollection AddPlatformOutbox<TContext>(
        this IServiceCollection services,
        string database)
        where TContext : DbContext, IMessageTenantContext
    {
        services.AddSingleton<IMessageInboxProcessor, MessageInboxProcessor<TContext>>();
        services.AddSingleton<IHostedService>(sp => Enabled(sp) &&
            !string.IsNullOrEmpty(sp.GetRequiredService<IConfiguration>().GetConnectionString(database))
                ? ActivatorUtilities.CreateInstance<OutboxDispatcher<TContext>>(sp)
                : new IdleService());
        return services;
    }

    public static IServiceCollection AddPlatformOutboxDispatcher<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        services.AddSingleton<IHostedService>(sp => Enabled(sp)
            ? ActivatorUtilities.CreateInstance<OutboxDispatcher<TContext>>(sp)
            : new IdleService());
        return services;
    }

    private static bool Enabled(IServiceProvider provider) =>
        !string.IsNullOrEmpty(provider.GetRequiredService<IConfiguration>().GetConnectionString("messaging"));

    private sealed class IdleService : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
