namespace UppaFederation.IntegrationsApi;
 
/// <summary>
/// Provides ERP connector provider and transport identifiers.
/// </summary>
public interface IErpConnectorProvider
{
    string ProviderKey { get; }
    string TransportKey { get; }
}

/// <summary>
/// Provides the provider and transport identifiers for an ERP connector.
/// </summary>
/// <param name="providerKey">The ERP connector provider identifier.</param>
/// <param name="transportKey">The ERP connector transport identifier.</param>
public sealed class ErpConnectorProvider(string providerKey, string transportKey) : IErpConnectorProvider
{
    public string ProviderKey { get; } = providerKey;
    public string TransportKey { get; } = transportKey;
}

/// <summary>
/// Maintains a case-insensitive registry of ERP connector providers and resolves providers by key.
/// </summary>
/// <param name="providers">The ERP connector providers to register.</param>
public sealed class ErpConnectorProviderRegistry(IEnumerable<IErpConnectorProvider> providers)
{
    private readonly IReadOnlyDictionary<string, IErpConnectorProvider> byKey = providers
        .ToDictionary(provider => provider.ProviderKey, StringComparer.OrdinalIgnoreCase);

    public IErpConnectorProvider Resolve(string providerKey) => byKey.TryGetValue(providerKey, out var provider)
        ? provider
        : throw new ConnectorFailure(422, "Connector provider is not registered.");
}
