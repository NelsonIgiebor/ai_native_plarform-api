using UppaFederation.Portal.Services;

namespace UppaFederation.Portal;

public static class ApplicationServiceExtensions
{
    public static IHostApplicationBuilder AddApplicationServices(this IHostApplicationBuilder builder)
    {
        builder.Services.AddServiceDiscovery();
        builder.AddPlatformMessaging("portal-api");
        builder.Services.AddScoped<IRealtimeEventHandler, BuilderTenantMetricsProjectionHandler>();

        builder.Services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, context, _) =>
            {
                document.Info = new()
                {
                    Title = "Uppa Portal Documentations",
                    Version = "v1",
                    Contact = new()
                    {
                        Name = "API Support"
                    }
                };
                return Task.CompletedTask;
            });
        });

        // WebApplicationBuilder already loads appsettings, environment variables,
        // and User Secrets. Do not reload these providers here.
         
        builder.Services.AddRateLimiting()
               .AddDatabase<UppaPortalDbContext>(builder.Configuration)
               .AddHttpContextAccessor()
               .AddSingleton(typeof(ISecurityService), typeof(SecurityService))
               .AddSingleton(typeof(IDbInitializerService), typeof(DbInitializerService))
               .AddMemoryCache()
               .Configure<FormOptions>(o =>
               {
                   o.ValueLengthLimit = 1_048_576;
                   o.MultipartBodyLengthLimit = 10 * 1024 * 1024;
                   o.MemoryBufferThreshold = 64 * 1024;

               })
               .ConfigureHttpJsonOptions(options =>
               {
                   options.SerializerOptions.WriteIndented = true;
                   options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                   options.SerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
                   options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
                   options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
               });

        builder.Services.AddSingleton<DatabaseService>();
        builder.EnrichNpgsqlDbContext<UppaPortalDbContext>();

        builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("JwtSettings"));

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddEndPoints(Assembly.GetExecutingAssembly());

        builder.Services.AddApiVersioning(opts =>
        {
            opts.ReportApiVersions = true;
            opts.DefaultApiVersion = new ApiVersion(1.0);
            opts.AssumeDefaultVersionWhenUnspecified = true;
            opts.ApiVersionReader = new UrlSegmentApiVersionReader();
        }).AddApiExplorer(opts =>
        {
            opts.GroupNameFormat = "'v'VVV";
            opts.SubstituteApiVersionInUrl = true;
        });

        builder.Services.ConfigureCorsPolicy(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? []);

        var encryptionKey = builder.Configuration["Encryption:Key"];
        if (string.IsNullOrWhiteSpace(encryptionKey) || Encoding.UTF8.GetByteCount(encryptionKey) is not (16 or 24 or 32))
            throw new InvalidOperationException("Encryption:Key must be configured as a 16, 24, or 32-byte secret.");

        var jwtKey = builder.Configuration["Auth:Jwt:Key"] ?? builder.Configuration["JwtSettings:SecretKey"];
        if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
            throw new InvalidOperationException("Auth:Jwt:Key must be configured with at least 32 characters.");

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = builder.Configuration["Auth:Jwt:Issuer"] ?? builder.Configuration["JwtSettings:Issuer"] ?? "uppa.portal",
                    ValidateAudience = true,
                    ValidAudience = builder.Configuration["Auth:Jwt:Audience"] ?? builder.Configuration["JwtSettings:Audience"] ?? "uppa.portal",
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1),
                    RoleClaimType = ClaimTypes.Role
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (string.IsNullOrEmpty(context.Token) && context.Request.Cookies.TryGetValue(SsoTokenCookie.Name, out var token))
                            context.Token = token;
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        if (!Guid.TryParse(userIdValue, out var userId))
                        {
                            context.Fail("The token subject is invalid.");
                            return;
                        }

                        var db = context.HttpContext.RequestServices.GetRequiredService<UppaPortalDbContext>();
                        var account = await db.Users.AsNoTracking()
                            .Where(user => user.Id == userId)
                            .Select(user => new { user.RecordState, user.IsLockedOut, user.PasswordChangedAt, user.CompanyId })
                            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

                        if (account is null || account.RecordState != RecordState.Active || account.IsLockedOut == true)
                        {
                            context.Fail("The account is inactive or locked.");
                            return;
                        }

                        if (!RoleNames.IsSuperAdmin(context.Principal!)
                            && (!account.CompanyId.HasValue || !await db.Companies.IgnoreQueryFilters().AsNoTracking()
                                .AnyAsync(company => company.Id == account.CompanyId.Value && company.RecordState == RecordState.Active,
                                    context.HttpContext.RequestAborted)))
                        {
                            context.Fail("The tenant is inactive.");
                            return;
                        }

                        var issuedAtValue = context.Principal?.FindFirstValue("auth_time");
                        if (!long.TryParse(issuedAtValue, out var issuedAtMilliseconds))
                        {
                            context.Fail("The token is missing its issue time.");
                            return;
                        }

                        if (account.PasswordChangedAt.HasValue
                            && account.PasswordChangedAt.Value.ToUniversalTime() > DateTimeOffset.FromUnixTimeMilliseconds(issuedAtMilliseconds).UtcDateTime)
                            context.Fail("The credentials changed after this token was issued.");
                    }
                };
            });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("SystemAdmin", policy => policy.RequireAuthenticatedUser()
                .RequireAssertion(context => RoleNames.IsSuperAdmin(context.User)));
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("PortalAuth", context =>
                System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(5),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        builder.Services.AddScoped<TokenService>();
        builder.Services.AddHttpClient<TcmbExchangeRateImporter>();
        builder.Services.AddHostedService<TcmbExchangeRateBackgroundService>();

        // Register application services
        builder.Services.AddScoped<IApplicationIntegratorKeyService, ApplicationIntegratorKeyService>();
        builder.Services.AddScoped<IApplicationEmbeddingService, ApplicationEmbeddingService>();
        builder.Services.AddScoped<IApplicationDocService, ApplicationDocService>();
        builder.Services.AddScoped<IApplicationClaimService, ApplicationClaimService>();
        builder.Services.AddScoped<IApplicationModuleIssueMessageService, ApplicationModuleIssueMessageService>();
        builder.Services.AddScoped<IApplicationModuleIssueService, ApplicationModuleIssueService>();
        builder.Services.AddScoped<IApplicationModuleService, ApplicationModuleService>();
        builder.Services.AddScoped<IApplicationMenuService, ApplicationMenuService>();
        builder.Services.AddScoped<ICompanyAppVersionService, CompanyAppVersionService>();
        builder.Services.AddScoped<ICompanyApplicationLicenceService, CompanyApplicationLicenceService>();
        builder.Services.AddScoped<ICompanyApplicationService, CompanyApplicationService>();
        builder.Services.AddScoped<ICompanyService, CompanyService>();
        builder.Services.AddScoped<IProjectApplicationService, ProjectApplicationService>();
        builder.Services.AddScoped<IUserApplicationChatService, UserApplicationChatService>();

        var defaultConnection = ResolvePortalConnectionString(builder.Configuration);

        builder.Services.AddSingleton<Npgsql.NpgsqlDataSource>(_ =>
        {
            var dataSourceBuilder = new Npgsql.NpgsqlDataSourceBuilder(defaultConnection);
            dataSourceBuilder.UseVector();
            return dataSourceBuilder.Build();
        });

        builder.Services
             .AddSignalR(options => options.EnableDetailedErrors = true)
           //  .AddMessagePackProtocol()
             .AddJsonProtocol(options =>
             {
                 //  options.PayloadSerializerOptions.WriteIndented = true;
                 options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                 options.PayloadSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
                 options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());

             });

        return builder;

    }


    public static IServiceCollection AddDatabase<T>(this IServiceCollection services, IConfiguration configuration)
         where T : DbContext
    {
        var connectionStr = ResolvePortalConnectionString(configuration);

        services.AddDbContext<T>(options =>
        {
            options.UseNpgsql(connectionStr, npgsqlOptions =>
            {
                npgsqlOptions.UseVector();
            });

            // Startup applies migrations against environments that may have been built from a
            // semantically identical snapshot by a different EF/Npgsql patch version. Keep
            // migration execution enabled while preventing that snapshot-only warning from
            // stopping the API before it can serve requests.
            options.ConfigureWarnings(x => x
                .Ignore(RelationalEventId.AmbientTransactionWarning)
                .Ignore(RelationalEventId.PendingModelChangesWarning));

        });
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

        return services;
    }

    private static string ResolvePortalConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("UppaPlatformDb2027")
            ?? configuration.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Database connection string is missing. Configure ConnectionStrings:DefaultConnection.");

        var connection = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);

        // Aspire supplies the host-side mapped endpoint through POSTGRES_* when the API
        // runs as a project resource. Prefer it to appsettings' local default (5432).
        var host = configuration["POSTGRES_HOST"];
        if (!string.IsNullOrWhiteSpace(host))
            connection.Host = host;

        if (int.TryParse(configuration["POSTGRES_PORT"], out var port) && port is > 0 and <= 65535)
            connection.Port = port;

        var database = configuration["POSTGRES_DATABASE"];
        if (!string.IsNullOrWhiteSpace(database))
            connection.Database = database;

        var username = configuration["POSTGRES_USER"];
        if (!string.IsNullOrWhiteSpace(username))
            connection.Username = username;

        var password = configuration["POSTGRES_PASSWORD"];
        if (!string.IsNullOrEmpty(password))
            connection.Password = password;

        return connection.ConnectionString;
    }

}

