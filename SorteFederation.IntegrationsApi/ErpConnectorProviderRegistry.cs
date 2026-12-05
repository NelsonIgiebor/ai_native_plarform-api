namespace SorteFederation.IntegrationsApi;

/// <summary>A registered ERP connection/provider key and the transport adapter used for it.</summary>
public interface IErpConnectorProvider
{
    string ProviderKey { get; }
    string TransportKey { get; }
}

public sealed class ErpConnectorProvider(string providerKey, string transportKey) : IErpConnectorProvider
{
    public string ProviderKey { get; } = providerKey;
    public string TransportKey { get; } = transportKey;
}

public sealed class ErpConnectorProviderRegistry(IEnumerable<IErpConnectorProvider> providers)
{
    private readonly IReadOnlyDictionary<string, IErpConnectorProvider> byKey = providers
        .ToDictionary(provider => provider.ProviderKey, StringComparer.OrdinalIgnoreCase);

    public IErpConnectorProvider Resolve(string providerKey) => byKey.TryGetValue(providerKey, out var provider)
        ? provider
        : throw new ConnectorFailure(422, "Connector provider is not registered.");
}
