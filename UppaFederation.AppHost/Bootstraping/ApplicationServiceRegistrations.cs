
using Aspire.Hosting.Dotnet;

namespace UppaFederation.AppHost;

public static class ApplicationServiceRegistrations
{
    public static IDistributedApplicationBuilder AddApplicationServices(this IDistributedApplicationBuilder builder)
    {
        IResourceBuilder<ParameterResource> outlineKey = builder.AddParameter("outline-key", secret: true);
        IResourceBuilder<ParameterResource> outlineUtilsSecret = builder.AddParameter("outline-utils-secret", secret: true);

        IResourceBuilder<ParameterResource> postgresUsr = builder.AddParameter("postgres-user", secret: true);
        IResourceBuilder<ParameterResource> postgresPwd = builder.AddParameter("postgres-password", secret: true);
        IResourceBuilder<ParameterResource> jwtSigningKey = builder.AddParameter("jwt-signing-key", secret: true);
        IResourceBuilder<ParameterResource> builderEncryptionKey = builder.AddParameter("builder-encryption-key", secret: true);
        IResourceBuilder<ParameterResource> portalEncryptionKey = builder.AddParameter("portal-encryption-key", secret: true);

        IResourceBuilder<ParameterResource> rabbitUser = builder.AddParameter("rabbitmq-user", secret: true);
        IResourceBuilder<ParameterResource> rabbitPwd = builder.AddParameter("rabbitmq-password", secret: true);

        static int GetPort(IConfiguration configuration, string key, int fallback) => int.TryParse(configuration[key], out var port) && port is > 0 and <= 65535 ? port : fallback;

        /*var mailpit = builder.AddMailPit(name: "mailpit", httpPort: 8025, smtpPort: 1025)
                             .WithDataVolume("mailpit-data")
                             .ExcludeFromManifest()
                             ;*/

        var dockerComposeEnvironment = builder.AddDockerComposeEnvironment("env");

        var externalApiSettings = builder.Configuration.GetSection("ExternalAPiSettings").Get<ExternalServiceUrl>();

        IResourceBuilder<ExternalServiceResource>? figmaExternalService = null;
        if (externalApiSettings?.Enabled == true)
        {
            foreach (var (configuredApi, index) in externalApiSettings.Apis.Select((configuredApi, index) => (configuredApi, index)))
            {
                var endpoint = $"{configuredApi.BaseUrl.TrimEnd('/')}/{configuredApi.ApiUrl.TrimStart('/')}";
                var name = configuredApi.Name ?? $"external-service-{index + 1}";

                var externalService = builder.AddExternalService(name.Trim(), endpoint);

                if (string.Equals(name.Trim(), "Figma-Api", StringComparison.OrdinalIgnoreCase))
                {
                    figmaExternalService = externalService;
                }
            }
        }

        var cache = builder.AddRedis("cache").WithIconName("memory").WithRedisInsight(delegate (IResourceBuilder<RedisInsightResource> a)
        {
            a.WithContainerName("redis-insight");
        })
       .WithRedisCommander(delegate (IResourceBuilder<RedisCommanderResource> c)
       {
           c.WithContainerName("redis-commander");
       })
       .WithLifetime(ContainerLifetime.Persistent);

        var messaging = RabbitMQBuilderExtensions
            .AddRabbitMQ(port: GetPort(builder.Configuration, "RabbitMQ:Port", 5672), builder: builder, name: "messaging", userName: rabbitUser, password: rabbitPwd)
            .WithManagementPlugin(15672)
            .WithContainerName("UppaPlatform-rabbitmq")
            .WithEnvironment("TZ", "Europe/Istanbul")
            .WithEnvironment("RABBITMQ_DEFAULT_VHOST", "/")
            .WithEnvironment("RABBITMQ_DEFAULT_USER", rabbitUser)
            .WithEnvironment("RABBITMQ_DEFAULT_PASSWORD", rabbitPwd)
            .WithDataVolume("UppaPlatform-rabbitmq_vol")
            .WithLifetime(ContainerLifetime.Persistent);

        /* builder.AddContainer("caddy-proxy", "caddy:2-alpine")
                             .WithContainerName("caddy-proxy")
                             .WithVolume(name: "caddy-data", target: "/data")
                             .WithVolume(name: "caddy-config", target: "/config")
                             .WithEndpoint(port: GetPort(builder.Configuration, "CaddyProxy:HttpPort", 8080), targetPort: 80, scheme: "http", name: "http", isProxied: false, isExternal: true)
                             .WithEndpoint(port: GetPort(builder.Configuration, "CaddyProxy:AdminPort", 8181), targetPort: 81, scheme: "http", name: "admin", isProxied: false, isExternal: true)
                             .WithEndpoint(port: GetPort(builder.Configuration, "CaddyProxy:HttpsPort", 8443), targetPort: 443, scheme: "https", name: "https", isProxied: false, isExternal: true)
                             .WithExternalHttpEndpoints()
                             .WithEnvironment("TZ", "Europe/Istanbul")
                             .WithEnvironment("DISABLE_IPV6", "true")
                             .WithLifetime(ContainerLifetime.Persistent);*/

        builder.AddContainer("proxy-manager", "jc21/nginx-proxy-manager:latest")
               .WithContainerName("nginx-proxy-manager")
               .WithVolume(name: "nginx-proxy-manager-data", target: "/data")
               .WithVolume(name: "nginx-proxy-manager-letsencrypt", target: "/etc/letsencrypt")
               .WithEndpoint(port: GetPort(builder.Configuration, "NginxProxyManager:HttpPort", 8080), targetPort: 80, scheme: "http", name: "http", isProxied: false, isExternal: true)
               .WithEndpoint(port: GetPort(builder.Configuration, "NginxProxyManager:AdminPort", 8181), targetPort: 81, scheme: "http", name: "admin", isProxied: false, isExternal: true)
               .WithEndpoint(port: GetPort(builder.Configuration, "NginxProxyManager:HttpsPort", 8443), targetPort: 443, scheme: "https", name: "https", isProxied: false, isExternal: true)
               .WithExternalHttpEndpoints()
               .WithEnvironment("TZ", "Europe/Istanbul")
               .WithEnvironment("DISABLE_IPV6", "true")
               .WithLifetime(ContainerLifetime.Persistent)
               .ExcludeFromManifest()
               ;

        var seq = builder.AddSeq("seq")
                      //   .WithDataVolume("seq-data")
                         .WithExternalHttpEndpoints()
                         .WithEnvironment("ACCEPT_EULA", "Y")
                         .WithLifetime(ContainerLifetime.Persistent)
                         // Local runs only: Seq starts without authentication.
                         .ExcludeFromManifest()
                         ;

        var vault = builder.AddContainer("vault", "hashicorp/vault:latest")
                            .WithEndpoint(port: GetPort(builder.Configuration, "Vault:HttpPort", 8200), targetPort: 8200, scheme: "http", name: "http", isProxied: false, isExternal: true)
                            .WithEnvironment("VAULT_LOG_LEVEL", "info")
                            .WithEnvironment("VAULT_DEV_ROOT_TOKEN_ID", "dev-root")  
                            .WithHttpHealthCheck("/v1/sys/health")                            
                            .WithExternalHttpEndpoints()
                            .WithLifetime(ContainerLifetime.Persistent)
                            .ExcludeFromManifest()
                           ;

        if (builder.ExecutionContext.IsPublishMode)
        { 
            var dockerHubUser = builder.AddParameter("dockerhub-user");
            var dockerHubReadToken = builder.AddParameter("dockerhub-read-token", secret: true);
            var gotifyAdminPassword = builder.AddParameter("gotify-admin-password", secret: true);
            var gotifyAppToken = builder.AddParameter("gotify-app-token", secret: true);
            // Six-field cron (with seconds). Default: daily 03:00. Dev .env: "0 */5 * * * *".
            var watchtowerSchedule = builder.AddParameter("watchtower-schedule", "0 0 3 * * *", publishValueAsDefault: true);

            var gotify = builder.AddContainer("gotify", "gotify/server")
                                .WithHttpEndpoint(port: 7777, targetPort: 80, name: "http")
                                .WithVolume("gotify-data", "/app/data")
                                .WithEnvironment("TZ", "Europe/Istanbul")
                                .WithEnvironment("GOTIFY_SERVER_SSL_ENABLED", "false")
                                .WithEnvironment("GOTIFY_SERVER_SSL_LETSENCRYPT_ENABLED", "false")
                                .WithEnvironment("GOTIFY_SERVER_SSL_LETSENCRYPT_ACCEPTTOS", "false")
                                .WithEnvironment("GOTIFY_DEFAULTUSER_NAME", "sorte")
                                .WithEnvironment("GOTIFY_DEFAULTUSER_PASS", gotifyAdminPassword)
                                .WithEnvironment("GOTIFY_LOCALAUTH_ENABLED", "true");

            // nickfedor/watchtower is the maintained fork of the archived containrrr/watchtower
            // and negotiates the Docker API version itself (needed for Docker Engine 29+).
            builder.AddContainer("watchtower", "nickfedor/watchtower")
                   .WithBindMount(source: "/var/run/docker.sock", target: "/var/run/docker.sock")
                   .WithEnvironment("TZ", "Europe/Istanbul")
                   .WithEnvironment("WATCHTOWER_CLEANUP", "true")
                   .WithEnvironment("WATCHTOWER_LABEL_ENABLE", "true")
                   .WithEnvironment("WATCHTOWER_SCHEDULE", watchtowerSchedule)
                   .WithEnvironment("REPO_USER", dockerHubUser)
                   .WithEnvironment("REPO_PASS", dockerHubReadToken)
                   .WithEnvironment("WATCHTOWER_NOTIFICATIONS", "gotify")
                   .WithEnvironment("WATCHTOWER_NOTIFICATION_GOTIFY_URL", gotify.GetEndpoint("http"))
                   .WithEnvironment("WATCHTOWER_NOTIFICATION_GOTIFY_TOKEN", gotifyAppToken)
                   .WithEnvironment("WATCHTOWER_NOTIFICATION_GOTIFY_TLS_SKIP_VERIFY", "true")
                   .WaitFor(gotify);
        }

        var chatModel = builder.AddOllama("ollama", 11434)
             .WithLifetime(ContainerLifetime.Persistent).WithDataVolume()
             .WithOtlpExporter();

        var ollamaChatModel = chatModel.AddModel("ollama-chat", "qwen3:8b"); // "qwen3:8b" "Qwen4-35B-A3B");
        var embeddingModel = chatModel.AddModel("ollama-embeddings", "qwen3-embedding:0.6b");

        var postgresHostPort = GetPort(builder.Configuration, "POSTGRESQL_HOST_PORT", 5432);
        var postgres = builder.AddPostgres("postgres", postgresUsr, postgresPwd, postgresHostPort)
                              .WithDataVolume("uppaplatform-builder-portal-data")
                              .WithPgAdmin()
                              .WithImage("pgvector/pgvector", "pg18")
                              .WithLifetime(ContainerLifetime.Persistent);

        var portalDb = postgres.AddDatabase("UppaPlatformDb2027");
        var platformBuilderDb = postgres.AddDatabase("UppaPlatformBuilderDb2027");
        var blobDb = postgres.AddDatabase("UppaPlatformBlobDb2027");


        var outlineDb = postgres.AddDatabase("UppaPlatformOutlineDb2027");
        var outlinePort = GetPort(builder.Configuration, "Outline:HttpPort", 3000);
        var outlineUrl = builder.Configuration["Outline:PublicUrl"];

        if (string.IsNullOrWhiteSpace(outlineUrl)) outlineUrl = $"http://localhost:{outlinePort}";

        var outlineCollaborationUrl = builder.Configuration["Outline:CollaborationUrl"];

        if (string.IsNullOrWhiteSpace(outlineCollaborationUrl)) outlineCollaborationUrl = outlineUrl;

        builder.AddContainer("uppa-outline-knowledge", "docker.getoutline.com/outlinewiki/outline:latest")
               .WithBindMount("storage-data", "/var/lib/outline/data")
               .WithEndpoint(port: outlinePort, targetPort: 3000, scheme: "http", name: "http", isProxied: false, isExternal: true)
               .WithExternalHttpEndpoints()
               .WithEnvironment("PORT", "3000")
               .WithEnvironment("URL", outlineUrl)
               .WithEnvironment("COLLABORATION_URL", outlineCollaborationUrl)
               .WithEnvironment("DEFAULT_LANGUAGE", "tr_TR")
               .WithEnvironment("RATE_LIMITER_ENABLED", "true")
               .WithEnvironment("RATE_LIMITER_REQUESTS", "1000")
               .WithEnvironment("RATE_LIMITER_DURATION_WINDOW", "60")
               .WithEnvironment("WEB_CONCURRENCY", "1")
               .WithEnvironment("LOG_LEVEL", "info")
               .WithEnvironment("SECRET_KEY", outlineKey)
               .WithEnvironment("UTILS_SECRET", outlineUtilsSecret)
               .WithEnvironment("DATABASE_URL", outlineDb.Resource.UriExpression)
               .WithEnvironment("PGSSLMODE", "disable")
               .WithEnvironment("REDIS_URL", cache.Resource.UriExpression)
               .WithEnvironment("FILE_STORAGE", "local")
               .WithEnvironment("FILE_STORAGE_LOCAL_ROOT_DIR", "/var/lib/outline/data")
               .WithReference(outlineDb).WaitFor(outlineDb)
               .WithReference(cache).WaitFor(cache)
               .WithLifetime(ContainerLifetime.Persistent)
               .ExcludeFromManifest()
              ;

        var gatewayPort = GetPort(builder.Configuration, "GATEWAY_HOST_PORT", 11000);
        var waitActionsCatalog = new Dictionary<string, Action<IResourceBuilder<DotnetProjectResource>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["postgres"] = service => service.WaitFor(postgres),
            ["portalDb"] = service => service.WaitFor(portalDb),
            ["platformBuilderDb"] = service => service.WaitFor(platformBuilderDb),
            ["blobDb"] = service => service.WaitFor(blobDb),
            ["cache"] = service => service.WaitFor(cache),
            ["messaging"] = service => service.WaitFor(messaging),
            ["ollama-chat"] = service => service.WaitFor(ollamaChatModel),
            ["ollama-embeddings"] = service => service.WaitFor(embeddingModel),
            ["seq"] = service => service.WaitFor(seq)
        };

        var referenceActionsCatalog = new Dictionary<string, Action<IResourceBuilder<DotnetProjectResource>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["cache"] = service => service.WithReference(cache),
            ["messaging"] = service => service.WithReference(messaging),
            ["ollama-chat"] = service => service.WithReference(ollamaChatModel),
            ["ollama-embeddings"] = service => service.WithReference(embeddingModel),
            ["seq"] = service => service.WithReference(seq),
           // ["mailpit"] = service => service.WithReference(mailpit)
        };

        var connectionStringActionsCatalog = new Dictionary<string, Action<IResourceBuilder<DotnetProjectResource>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["portalDb"] = service => service.WithReference(portalDb),
            ["platformBuilderDb"] = service => service.WithReference(platformBuilderDb),
            ["blobDb"] = service => service.WithReference(blobDb)
        };

        var environmentTokens = new Dictionary<string, Action<IResourceBuilder<DotnetProjectResource>, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["environment-name"] = (service, key) => service.WithEnvironment(key, builder.Environment.EnvironmentName),
            ["jwt-signing-key"] = (service, key) => service.WithEnvironment(key, jwtSigningKey),
            ["builder-encryption-key"] = (service, key) => service.WithEnvironment(key, builderEncryptionKey),
            ["portal-encryption-key"] = (service, key) => service.WithEnvironment(key, portalEncryptionKey),
            ["postgres-user"] = (service, key) => service.WithEnvironment(key, postgresUsr),
            ["postgres-password"] = (service, key) => service.WithEnvironment(key, postgresPwd),
            ["rabbitmq-user"] = (service, key) => service.WithEnvironment(key, rabbitUser),
            ["rabbitmq-password"] = (service, key) => service.WithEnvironment(key, rabbitPwd),
            ["postgres-host"] = (service, key) => service.WithEnvironment(key, postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Host)),
            ["postgres-port"] = (service, key) => service.WithEnvironment(key, postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Port)),
            ["portal-database"] = (service, key) => service.WithEnvironment(key, portalDb.Resource.DatabaseName),
            ["builder-database"] = (service, key) => service.WithEnvironment(key, platformBuilderDb.Resource.DatabaseName),
            ["blob-database"] = (service, key) => service.WithEnvironment(key, blobDb.Resource.DatabaseName),
            ["gateway-host-port"] = (service, key) => service.WithEnvironment(key, gatewayPort.ToString())
        };

        var apiServices = ApiProjectManifestRegistration.Register(
                                                                    builder,
                                                                    referenceActionsCatalog,
                                                                    connectionStringActionsCatalog,
                                                                    waitActionsCatalog,
                                                                    environmentTokens);

        if (figmaExternalService is not null &&
            apiServices.ProjectResources.TryGetValue("designer-studio-service", out var designStudioApi))
        {
            designStudioApi.WithReference(figmaExternalService);
        }
        // LoadBalancing/appsettings.json points the YARP clusters at bare service names. Service discovery
        // doesn't rewrite those inside containers, so the gateway would connect on port 80 and return 502.
        // Pass each service's real endpoint explicitly; this also works for local `aspire run`.
        if (apiServices.Resources.TryGetValue("gateway", out var gatewayService))
        {
            var gatewayClusters = new (string Cluster, string Resource)[]
            {
                ("portalservice", "portal-service"),
                ("builderservice", "portal-builder"),
                ("blobservice", "blob-builder"),
                ("paymentservice", "payment-service"),
                ("designerstudioservice", "designer-studio-service"),
                ("realtimeservice", "realtime-service")
            };

            foreach (var (cluster, resourceName) in gatewayClusters)
            {
                if (apiServices.Resources.TryGetValue(resourceName, out var target))
                {
                    gatewayService.WithEnvironment(
                        $"ReverseProxy__Clusters__{cluster}__Destinations__{cluster}__Address", target.GetEndpoint("http"));
                }
            }
        }

        var npmCommand = OperatingSystem.IsWindows() ? "npm.cmd" : "npm";

        if (apiServices.Resources.TryGetValue("portal-service", out var portalService))
        {
            builder.AddExecutable("builder-studio", npmCommand, "../../Clients/AntsoftBuilder", "run", "start:aspire")
                .WithReference(portalService).WaitFor(portalService)
                .WithHttpEndpoint(port: 4202, targetPort: 4202, isProxied: false)
                .WithExternalHttpEndpoints()
                .ExcludeFromManifest();

            builder.AddExecutable("portal-ui", npmCommand, "../../Clients/SortePlatformPortal", "run", "start:aspire")
                .WithReference(portalService).WaitFor(portalService)
                .WithHttpEndpoint(port: 4204, targetPort: 4204, isProxied: false)
                .WithExternalHttpEndpoints()
                .ExcludeFromManifest();
        }

        if (apiServices.Resources.TryGetValue("designer-studio-service", out var designStudioService))
        {
            builder.AddExecutable("design-studio-ui", npmCommand, "../../Clients/ANTSoftDesignStudio", "run", "start:aspire")
                .WithReference(designStudioService).WaitFor(designStudioService)
                .WithHttpEndpoint(port: 4203, targetPort: 4203, isProxied: false)
                .WithExternalHttpEndpoints()
                .ExcludeFromManifest();
        }

        dockerComposeEnvironment.ConfigureComposeFile(compose =>
        {
            // Fixed Compose project name: all containers are grouped as one "sorte" stack
            // (Docker Desktop, Portainer, `docker compose ls`) no matter which folder the file is in.
            // Changing it creates a new stack with new volume names on the server.
            compose.Name = "sorte";

            var watchtowerProjectNames = apiServices.WatchtowerResourceNames;

            foreach (var name in watchtowerProjectNames)
            {
                if (!compose.Services.TryGetValue(name, out var service))
                {
                    throw new InvalidOperationException(
                        $"Expected Aspire Docker Compose service '{name}' was not generated; Watchtower labels could not be applied.");
                }

                service.Labels ??= new Dictionary<string, string>();
                service.Labels["com.centurylinklabs.watchtower.enable"] = "true";
            }
        });

        return builder;

    }
}
