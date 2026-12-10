using Microsoft.Extensions.DependencyInjection;

namespace UppaFederation.Assistant;

public static class AssistantServiceCollectionExtensions
{
    /// <summary>
    /// Registers the UPPA assistant harness services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddUppaAssistantHarness(this IServiceCollection services)
    {
        services.AddScoped<AssistantAgentFactory>();
        return services;
    }
}
