using SorteFederation.Execution.Contracts;
using System.Text.Json;

namespace SorteFederation.Connectors.Json;

public interface IDataAdapter
{
    ConnectorManifestV1 Describe();
    JsonElement Map(MapRequestV1 request, CancellationToken ct = default);
}
public sealed class AdapterValidationException(string message) : Exception(message);
