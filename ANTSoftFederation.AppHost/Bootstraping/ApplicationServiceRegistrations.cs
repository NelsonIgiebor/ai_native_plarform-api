
namespace SorteFederation.AppHost;

public static class ApplicationServiceRegistrations
{
    public static IDistributedApplicationBuilder AddApplicationServices(this IDistributedApplicationBuilder builder)
    {

        IResourceBuilder<ParameterResource> postgresUsr = builder.AddParameter("postgres-user", secret: true);
        IResourceBuilder<ParameterResource> postgresPwd = builder.AddParameter("postgres-password", secret: true);
        IResourceBuilder<ParameterResource> jwtSigningKey = builder.AddParameter("jwt-signing-key", secret: true);
        IResourceBuilder<ParameterResource> builderEncryptionKey = builder.AddParameter("builder-encryption-key", secret: true);
        IResourceBuilder<ParameterResource> portalEncryptionKey = builder.AddParameter("portal-encryption-key", secret: true);

        IResourceBuilder<ParameterResource> rabbitUser = builder.AddParameter("rabbitmq-user", secret: true);
        IResourceBuilder<ParameterResource> rabbitPwd = builder.AddParameter("rabbitmq-password", secret: true);

        static int GetPort(IConfiguration configuration, string key, int fallback) => int.TryParse(configuration[key], out var port) && port is > 0 and <= 65535 ? port : fallback;

        var mailpit = builder.AddMailPit(name: "mailpit", httpPort: 8025, smtpPort: 1025)
                             .WithDataVolume("mailpit-data")
                             .ExcludeFromManifest()
                             ;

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
            .WithContainerName("sorte-rabbitmq")
            .WithEnvironment("TZ", "Europe/Istanbul")
            .WithEnvironment("RABBITMQ_DEFAULT_VHOST", "/")
            .WithEnvironment("RABBITMQ_DEFAULT_USER", rabbitUser)
            .WithEnvironment("RABBITMQ_DEFAULT_PASSWORD", rabbitPwd)
            .WithDataVolume("sorte-rabbitmq_vol")
            .WithLifetime(ContainerLifetime.Persistent);

        var realtimeService = builder.AddDotnetProject("sorte-realtime-service", "../ANTSoftFederation.Realtime/SorteFederation.Realtime.csproj")
            .WithHttpHealthCheck("/health", endpointName: "http")
            .WithEndpoint("http", delegate (EndpointAnnotation endpoint)
        {
            endpoint.IsProxied = false;
        }).WithEnvironment(delegate (EnvironmentCallbackContext context)
        {
            context.EnvironmentVariables["Auth__Jwt__Issuer"] = "sorte.portal";
            context.EnvironmentVariables["Auth__Jwt__Audience"] = "sorte";
            context.EnvironmentVariables["Auth__Jwt__Key"] = jwtSigningKey.Resource;
            context.EnvironmentVariables["RABBITMQ_DEFAULT_USER"] = rabbitUser.Resource;
            context.EnvironmentVariables["RABBITMQ_DEFAULT_PASSWORD"] = rabbitPwd.Resource;
        })
        .WithReference(messaging).WaitFor(messaging)
        .WithOtlpExporter()
        ;

        if (builder.ExecutionContext.IsPublishMode)
        {
            // Deployment-only containers: Watchtower keeps every service labelled
            // com.centurylinklabs.watchtower.enable=true (see ConfigureComposeFile below) on the
            // newest pushed image, and Gotify receives its notifications. Neither starts in local runs.
            // Values come from the deployment's .env file; nothing secret is kept in code.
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

        var paymentService = builder.AddDotnetProject("sorte-payment-service", "../ANTSoftFederation.PaymentGateway/SorteFederation.PaymentGateway.csproj")
          .WithHttpHealthCheck("/health", endpointName: "http")
          .WithEndpoint("http", delegate (EndpointAnnotation endpoint)
          {
              endpoint.IsProxied = false;
          })
          .WithUrlForEndpoint("http", (e) =>
          {
              return new() { Url = "/scalar", DisplayText = "Payment gateway API Docs." };
          })
         .WithEnvironment(delegate (EnvironmentCallbackContext context)
          {
              context.EnvironmentVariables["Auth__Jwt__Issuer"] = "sorte.portal";
              context.EnvironmentVariables["Auth__Jwt__Audience"] = "sorte";
              context.EnvironmentVariables["Auth__Jwt__Key"] = jwtSigningKey.Resource;
              context.EnvironmentVariables["RABBITMQ_DEFAULT_USER"] = rabbitUser.Resource;
              context.EnvironmentVariables["RABBITMQ_DEFAULT_PASSWORD"] = rabbitPwd.Resource;
          })
          .WithReference(messaging).WaitFor(messaging)
          .WithOtlpExporter()
          ;

        var chatModel = builder.AddOllama("sorte-platform-ollama", 11434)
             .WithLifetime(ContainerLifetime.Persistent).WithDataVolume()
             .WithOtlpExporter();

        var ollamaChatModel = chatModel.AddModel("ollama-chat", "qwen3:8b");
        var embeddingModel = chatModel.AddModel("ollama-embeddings", "qwen3-embedding:0.6b");

        var postgres = builder.AddPostgres("postgres", postgresUsr, postgresPwd)
                              .WithDataVolume("sorte-platform-builder-portal-data")
                              .WithPgAdmin()
                              .WithImage("pgvector/pgvector", "pg18")
                              .WithLifetime(ContainerLifetime.Persistent);

        var portalDb = postgres.AddDatabase("SortePlatformDb2027");
        var platformBuilderDb = postgres.AddDatabase("SortePlatformBuilderDb2027");
        var blobDb = postgres.AddDatabase("SortePlatformBlobDb2027");

        var portalService = builder.AddDotnetProject("sorte-portal-service", "../ANTSoftFederation.Portal/SorteFederation.Portal.csproj")
            .WithHttpHealthCheck("/health", endpointName: "http")
            .WithEndpoint("http", delegate (EndpointAnnotation endpoint)
        {
            endpoint.IsProxied = false;
        }).WithExternalHttpEndpoints()
            .WithUrlForEndpoint("http", (EndpointReference e) => new ResourceUrlAnnotation
            {
                Url = "/scalar",
                DisplayText = "Sorte Portal API Docs."
            })
            .WithEnvironment(delegate (EnvironmentCallbackContext context)
            {
                context.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"] = builder.Environment.EnvironmentName;
                context.EnvironmentVariables["Auth__Jwt__Issuer"] = "sorte.portal";
                context.EnvironmentVariables["Auth__Jwt__Audience"] = "sorte";
                context.EnvironmentVariables["Auth__Jwt__Key"] = jwtSigningKey.Resource;
                context.EnvironmentVariables["Encryption__Key"] = portalEncryptionKey.Resource;
                context.EnvironmentVariables["POSTGRES_HOST"] = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Host);
                context.EnvironmentVariables["POSTGRES_PORT"] = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Port);
                context.EnvironmentVariables["POSTGRES_USER"] = postgresUsr.Resource;
                context.EnvironmentVariables["POSTGRES_PASSWORD"] = postgresPwd.Resource;
                context.EnvironmentVariables["POSTGRES_DATABASE"] = portalDb.Resource.DatabaseName;
                context.EnvironmentVariables["RABBITMQ_DEFAULT_USER"] = rabbitUser.Resource;
                context.EnvironmentVariables["RABBITMQ_DEFAULT_PASSWORD"] = rabbitPwd.Resource;
                context.EnvironmentVariables["JwtSettings__Issuer"] = "sorte.portal";
                context.EnvironmentVariables["JwtSettings__Audience"] = "sorte";
                context.EnvironmentVariables["JwtSettings__SecretKey"] = jwtSigningKey.Resource;
            })
            .WithReference(portalDb).WaitFor(postgres)
            .WithReference(cache).WaitFor(cache)
            .WithReference(messaging)
            .WithReference(realtimeService)
            .WithOtlpExporter()
            ;

        var platformBuilderService = builder.AddDotnetProject("sorte-portal-builder", "../ANTSoftFederation.Builders/SorteFederation.Builders.csproj")
            .WithHttpHealthCheck("/health", endpointName: "http")
            .WithEndpoint("http", delegate (EndpointAnnotation endpoint)
            {
                endpoint.IsProxied = false;
            }).WithExternalHttpEndpoints()
            .WithUrlForEndpoint("http", url =>
            {
                url.Url = "/hangfire";
                url.DisplayText = "Sorte Hangfire Dashboard.";
            })
            .WithUrlForEndpoint("http", (EndpointReference e) => new ResourceUrlAnnotation
            {
                Url = "/scalar",
                DisplayText = "Sorte Builder API Docs."
            })
            .WithEnvironment(delegate (EnvironmentCallbackContext context)
            {
                context.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"] = builder.Environment.EnvironmentName;
                context.EnvironmentVariables["Auth__Jwt__Issuer"] = "sorte.portal";
                context.EnvironmentVariables["Auth__Jwt__Audience"] = "sorte";
                context.EnvironmentVariables["Auth__Jwt__Key"] = jwtSigningKey.Resource;
                context.EnvironmentVariables["Encryption__Key"] = builderEncryptionKey.Resource;
                context.EnvironmentVariables["POSTGRES_HOST"] = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Host);
                context.EnvironmentVariables["POSTGRES_PORT"] = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Port);
                context.EnvironmentVariables["POSTGRES_USER"] = postgresUsr.Resource;
                context.EnvironmentVariables["POSTGRES_PASSWORD"] = postgresPwd.Resource;
                context.EnvironmentVariables["POSTGRES_DATABASE"] = platformBuilderDb.Resource.DatabaseName;
                context.EnvironmentVariables["RABBITMQ_DEFAULT_USER"] = rabbitUser.Resource;
                context.EnvironmentVariables["RABBITMQ_DEFAULT_PASSWORD"] = rabbitPwd.Resource;
                context.EnvironmentVariables["JwtSettings__Issuer"] = "sorte.portal";
                context.EnvironmentVariables["JwtSettings__Audience"] = "sorte";
                context.EnvironmentVariables["JwtSettings__SecretKey"] = jwtSigningKey.Resource;
            })
            .WithReference(platformBuilderDb)
            .WithReference(ollamaChatModel).WaitFor(ollamaChatModel)
            .WithReference(embeddingModel)
            .WaitFor(postgres)
            .WithReference(cache).WaitFor(cache)
            .WithReference(messaging)
            .WithReference(realtimeService)
            .WithOtlpExporter()
            ;

        var platformBlobService = builder.AddDotnetProject("sorte-blob-builder", "../ANTSoftFederation.BlobApi/SorteFederation.BlobApi.csproj")
            .WithHttpHealthCheck("/health", endpointName: "http")
            .WithEndpoint("http", delegate (EndpointAnnotation endpoint)
            {
                endpoint.IsProxied = false;
            }).WithExternalHttpEndpoints()
            .WithUrlForEndpoint("http", (EndpointReference e) => new ResourceUrlAnnotation
            {
                Url = "/scalar",
                DisplayText = "Sorte Blob API Docs."
            })
            .WithEnvironment(delegate (EnvironmentCallbackContext context)
            {
                context.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"] = builder.Environment.EnvironmentName;
                context.EnvironmentVariables["Auth__Jwt__Issuer"] = "sorte.portal";
                context.EnvironmentVariables["Auth__Jwt__Audience"] = "sorte";
                context.EnvironmentVariables["Auth__Jwt__Key"] = jwtSigningKey.Resource;
                context.EnvironmentVariables["POSTGRES_HOST"] = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Host);
                context.EnvironmentVariables["POSTGRES_PORT"] = postgres.Resource.PrimaryEndpoint.Property(EndpointProperty.Port);
                context.EnvironmentVariables["POSTGRES_USER"] = postgresUsr.Resource;
                context.EnvironmentVariables["POSTGRES_PASSWORD"] = postgresPwd.Resource;
                context.EnvironmentVariables["POSTGRES_DATABASE"] = blobDb.Resource.DatabaseName;
                context.EnvironmentVariables["RABBITMQ_DEFAULT_USER"] = rabbitUser.Resource;
                context.EnvironmentVariables["RABBITMQ_DEFAULT_PASSWORD"] = rabbitPwd.Resource;
                context.EnvironmentVariables["JwtSettings__Issuer"] = "sorte.portal";
                context.EnvironmentVariables["JwtSettings__Audience"] = "sorte";
                context.EnvironmentVariables["JwtSettings__SecretKey"] = jwtSigningKey.Resource;
            })
            .WithReference(blobDb).WaitFor(blobDb)
            .WithReference(cache).WaitFor(cache)
            .WithReference(messaging).WaitFor(messaging)
            .WithOtlpExporter()
            ;

        var designStudioService = builder.AddDotnetProject("sorte-designer-studio-service", "../ANTSoftFederation.DesignerStudio/SorteFederation.DesignerStudio.csproj")
                                 .WithHttpHealthCheck("/health", endpointName: "http")
                                 .WithEndpoint("http", endpoint =>
                                 {
                                     endpoint.IsProxied = false;
                                 })
                                 .WithEnvironment("Auth__Jwt__Issuer", "sorte.portal")
                                 .WithEnvironment("Auth__Jwt__Audience", "sorte")
                                 .WithEnvironment("Auth__Jwt__Key", jwtSigningKey)
                                 .WithExternalHttpEndpoints()
                                 .WithUrlForEndpoint("http", (e) =>
                                 {
                                     return new() { Url = "/scalar", DisplayText = "Designer Studio API Docs." };
                                 })
                                 .WithVolume("designer_studio_template_db", "/Contents/Data", env: "DESIGNER_TEMPLATE_PACKAGES_PATH")
                                 .WithReference(messaging).WaitFor(messaging)
                                 .WaitFor(realtimeService)
                                 .WithOtlpExporter()
                                 .WithReference(realtimeService)
                              ;


        var integrationsApi = builder.AddDotnetProject("sorte-integrations-service", "../SorteFederation.IntegrationsApi/SorteFederation.IntegrationsApi.csproj")
                               .WithHttpHealthCheck("/health", endpointName: "http")
                               .WithEndpoint("http", delegate (EndpointAnnotation endpoint)
                               {
                                   endpoint.IsProxied = false;
                               })
                               .WithEnvironment("Auth__Jwt__Issuer", "sorte.portal")
                               .WithEnvironment("Auth__Jwt__Audience", "sorte")
                               .WithEnvironment("Auth__Jwt__Key", jwtSigningKey)
                               .WithExternalHttpEndpoints()
                               .WithUrlForEndpoint("http", (e) =>
                               {
                                   return new() { Url = "/scalar", DisplayText = "Sorte Integrations API Docs." };
                               })
                               .WithReference(cache)
                               .WithOtlpExporter()
                              ;


        if (figmaExternalService is not null)
        {
            designStudioService.WithReference(figmaExternalService);
        }

        var gatewayPort = GetPort(builder.Configuration, "GATEWAY_HOST_PORT", 11000);

        var gateway = builder.AddDotnetProject("sorte-gateway", "../ANTSoftFederation.LoadBalancing/SorteFederation.LoadBalancing.csproj")
                             .WithHttpHealthCheck("/health", endpointName: "http")
                             .WithEndpoint("http", endpoint =>
                             {
                                 endpoint.IsProxied = false;
                             })
                             .WithExternalHttpEndpoints()
                             .WithEnvironment("JwtSettings__Issuer", "sorte.portal")
                             .WithEnvironment("JwtSettings__Audience", "sorte")
                             .WithEnvironment("JwtSettings__SecretKey", jwtSigningKey)
                             .WithEnvironment("GATEWAY_HOST_PORT", gatewayPort.ToString())
                             // appsettings.json points the YARP clusters at bare service names (http://sorte-portal-service/).
                             // Service discovery doesn't rewrite those inside containers, so the gateway would connect on
                             // port 80 and return 502. Pass each service's real address explicitly (as compose.yaml does).
                             .WithEnvironment("ReverseProxy__Clusters__portalservice__Destinations__portalservice__Address", portalService.GetEndpoint("http"))
                             .WithEnvironment("ReverseProxy__Clusters__builderservice__Destinations__builderservice__Address", platformBuilderService.GetEndpoint("http"))
                             .WithEnvironment("ReverseProxy__Clusters__blobservice__Destinations__blobservice__Address", platformBlobService.GetEndpoint("http"))
                             .WithEnvironment("ReverseProxy__Clusters__paymentservice__Destinations__paymentservice__Address", paymentService.GetEndpoint("http"))
                             .WithEnvironment("ReverseProxy__Clusters__designerstudioservice__Destinations__designerstudioservice__Address", designStudioService.GetEndpoint("http"))
                             .WithEnvironment("ReverseProxy__Clusters__realtimeservice__Destinations__realtimeservice__Address", realtimeService.GetEndpoint("http"))
                             .WithUrlForEndpoint("http", url => url.DisplayText = "Gateway-Service")
                             .WithReference(portalService).WaitFor(portalService)
                             .WithReference(platformBuilderService).WaitFor(platformBuilderService)
                             .WithReference(platformBlobService).WaitFor(platformBlobService)
                             .WithReference(designStudioService).WaitFor(designStudioService)
                             .WithReference(paymentService).WaitFor(paymentService)
                             .WithReference(realtimeService).WaitFor(realtimeService)
                             .WithReference(integrationsApi).WaitFor(integrationsApi)
                             .WithOtlpExporter()
                              ;

        var webSite = builder.AddDotnetProject("sorte-web-site", "../ANTSoftFederation.WebSite/SorteFederation.WebSite.csproj")
                             .WithEndpoint("http", endpoint =>
                             {
                                 endpoint.IsProxied = false;
                             })
                             .WithExternalHttpEndpoints()
                             .WithOtlpExporter()
                             ;

        var npmCommand = OperatingSystem.IsWindows() ? "npm.cmd" : "npm";

        var studio = builder.AddExecutable("sorte-builder-studio", npmCommand, "../../Clients/AntsoftBuilder", "run", "start:aspire")
             //.WithReference(gateway).WaitFor(gateway)
             .WithReference(portalService).WaitFor(portalService)
             .WithHttpEndpoint(port: 4202, targetPort: 4202, isProxied: false)
             .WithExternalHttpEndpoints()
             .ExcludeFromManifest()
          ;

        var designStudioUi = builder.AddExecutable("sorte-design-studio-ui", npmCommand, "../../Clients/ANTSoftDesignStudio", "run", "start:aspire")
               // .WithReference(gateway).WaitFor(gateway)
               .WithReference(designStudioService).WaitFor(designStudioService)
               .WithHttpEndpoint(port: 4203, targetPort: 4203, isProxied: false)
               .WithExternalHttpEndpoints()
               .ExcludeFromManifest()
               ;

        var portalUi = builder.AddExecutable("sorte-portal-ui", npmCommand, "../../Clients/SortePlatformPortal", "run", "start:aspire")
              //  .WithReference(gateway).WaitFor(gateway)
              .WithReference(portalService).WaitFor(portalService)
              .WithHttpEndpoint(port: 4204, targetPort: 4204, isProxied: false)
              .WithExternalHttpEndpoints()
              .ExcludeFromManifest()
              ;

        dockerComposeEnvironment.ConfigureComposeFile(compose =>
        {
            // Fixed Compose project name: all containers are grouped as one "sorte" stack
            // (Docker Desktop, Portainer, `docker compose ls`) no matter which folder the file is in.
            compose.Name = "sorte";

            var watchtowerProjectNames = new[]
            {
                "sorte-realtime-service",
                "sorte-payment-service",
                "sorte-portal-service",
                "sorte-portal-builder",
                "sorte-blob-builder",
                "sorte-designer-studio-service",
                "sorte-integrations-service",
                "sorte-gateway",
                "sorte-web-site"
            };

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
