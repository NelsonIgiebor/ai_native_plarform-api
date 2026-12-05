using System.Text.Json;
using Aspire.Hosting.Dotnet;

namespace SorteFederation.AppHost;

internal sealed class ApiProjectManifest
{
    public List<ApiProjectDefinition> Services { get; init; } = [];
}

internal sealed class ApiProjectDefinition
{
    public string Name { get; init; } = "";
    public string Project { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public string HealthPath { get; init; } = "/health";
    public string EndpointName { get; init; } = "http";
    public bool DirectEndpoint { get; init; } = true;
    public bool ExternalEndpoints { get; init; } = true;
    public bool OpenTelemetry { get; init; } = true;
    public bool Watchtower { get; init; }
    public Dictionary<string, string> Environment { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> References { get; init; } = [];
    public List<string> ConnectionStrings { get; init; } = [];
    public List<string> WaitFor { get; init; } = [];
    public List<string> OptionalReferences { get; init; } = [];
    public List<ApiProjectUrl> Urls { get; init; } = [];
    public List<ApiProjectVolume> Volumes { get; init; } = [];
}

internal sealed class ApiProjectUrl
{
    public string Endpoint { get; init; } = "http";
    public string Url { get; init; } = "/scalar";
    public string DisplayText { get; init; } = "API";
}

internal sealed class ApiProjectVolume
{
    public string Name { get; init; } = "";
    public string Target { get; init; } = "";
    public string? EnvironmentName { get; init; }
}

internal sealed record ApiProjectRegistrationResult(
    IReadOnlyDictionary<string, IResourceBuilder<DotnetProjectResource>> Resources,
    IReadOnlyDictionary<string, IResourceBuilder<DotnetProjectResource>> ProjectResources,
    IReadOnlyList<string> WatchtowerResourceNames);

internal static class ApiProjectManifestRegistration
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static ApiProjectRegistrationResult Register(
        IDistributedApplicationBuilder builder,
        IReadOnlyDictionary<string, Action<IResourceBuilder<DotnetProjectResource>>> referenceActionsCatalog,
        IReadOnlyDictionary<string, Action<IResourceBuilder<DotnetProjectResource>>> connectionStringActionsCatalog,
        IReadOnlyDictionary<string, Action<IResourceBuilder<DotnetProjectResource>>> waitActionsCatalog,
        IReadOnlyDictionary<string, Action<IResourceBuilder<DotnetProjectResource>, string>> environmentTokens)
    {
        var configuration = builder.Configuration.GetSection("ApiServices");
        if (!configuration.GetValue("Enabled", true))
            return new(
                new Dictionary<string, IResourceBuilder<DotnetProjectResource>>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, IResourceBuilder<DotnetProjectResource>>(StringComparer.OrdinalIgnoreCase), []);

        var relativeManifestPath = configuration["ManifestPath"] ?? "api-services.json";
        var manifestPath = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, relativeManifestPath));
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"API services manifest was not found: {manifestPath}", manifestPath);

        var manifest = JsonSerializer.Deserialize<ApiProjectManifest>(File.ReadAllText(manifestPath), JsonOptions)
            ?? throw new InvalidDataException($"API services manifest is empty or invalid: {manifestPath}");

        var definitions = manifest.Services.Where(service => service.Enabled).ToArray();

        if (definitions.Any(service => string.IsNullOrWhiteSpace(service.Name) || string.IsNullOrWhiteSpace(service.Project)))
            throw new InvalidDataException("Every enabled API service needs a resource name and project path.");

        if (definitions.Select(service => service.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != definitions.Length)
            throw new InvalidDataException("API service resource names must be unique.");

        var referenceActions = referenceActionsCatalog.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var connectionStringActions = connectionStringActionsCatalog.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var waitActions = waitActionsCatalog.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var builders = new Dictionary<string, IResourceBuilder<DotnetProjectResource>>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in definitions)
        {
            var projectPath = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, definition.Project));
            if (!File.Exists(projectPath) || !string.Equals(Path.GetExtension(projectPath), ".csproj", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException($"API project '{definition.Name}' must point to an existing .csproj: {projectPath}", projectPath);
            if (waitActions.ContainsKey(definition.Name) || referenceActions.ContainsKey(definition.Name))
                throw new InvalidDataException($"API resource name '{definition.Name}' is already in use.");

            var service = builder.AddDotnetProject(definition.Name, projectPath);
            // An empty "healthPath" opts out (e.g. the static web site has no /health endpoint).
            if (!string.IsNullOrWhiteSpace(definition.HealthPath))
                service.WithHttpHealthCheck(definition.HealthPath, endpointName: definition.EndpointName);

            if (definition.DirectEndpoint)
                service.WithEndpoint(definition.EndpointName, endpoint => endpoint.IsProxied = false);
            if (definition.ExternalEndpoints)
                service.WithExternalHttpEndpoints();
            if (definition.OpenTelemetry)
                service.WithOtlpExporter();

            foreach (var (key, configuredValue) in definition.Environment)
            {
                if (configuredValue.StartsWith("$ref:", StringComparison.Ordinal))
                {
                    if (!environmentTokens.TryGetValue(configuredValue[5..], out var applyToken))
                        throw new InvalidDataException($"API '{definition.Name}' uses unknown environment token '{configuredValue}'.");
                    applyToken(service, key);
                }
                else service.WithEnvironment(key, configuredValue);
            }

            foreach (var volume in definition.Volumes)
                service.WithVolume(volume.Name, volume.Target, env: volume.EnvironmentName ?? throw new InvalidDataException($"Volume '{volume.Name}' for API '{definition.Name}' needs an environment variable name."));

            foreach (var url in definition.Urls)
                service.WithUrlForEndpoint(url.Endpoint, _ => new ResourceUrlAnnotation { Url = url.Url, DisplayText = url.DisplayText });

            builders.Add(definition.Name, service);
            referenceActions.Add(definition.Name, target => target.WithReference(service));
            waitActions.Add(definition.Name, target => target.WaitFor(service));
        }

        foreach (var definition in definitions)
        {
            var service = builders[definition.Name];
            foreach (var referenceName in definition.References)
            {
                if (!referenceActions.TryGetValue(referenceName, out var addReference))
                {
                    if (definition.OptionalReferences.Contains(referenceName, StringComparer.OrdinalIgnoreCase)) continue;
                    throw new InvalidDataException($"API '{definition.Name}' references unknown resource '{referenceName}'.");
                }
                addReference(service);
            }

            foreach (var connectionName in definition.ConnectionStrings)
            {
                if (!connectionStringActions.TryGetValue(connectionName, out var addConnectionString))
                    throw new InvalidDataException($"API '{definition.Name}' references unknown connection string resource '{connectionName}'.");
                addConnectionString(service);
            }

            foreach (var dependencyName in definition.WaitFor)
            {
                if (!waitActions.TryGetValue(dependencyName, out var addWait))
                    throw new InvalidDataException($"API '{definition.Name}' waits for unknown resource '{dependencyName}'.");
                addWait(service);
            }
        }

        return new(builders, builders, definitions.Where(service => service.Watchtower).Select(service => service.Name).ToArray());
    }
}
