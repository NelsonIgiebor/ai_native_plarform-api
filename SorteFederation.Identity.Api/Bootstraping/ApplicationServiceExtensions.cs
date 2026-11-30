namespace SorteFederation.Identity.Api.Bootstraping;

public static class ApplicationServiceExtensions
{
    public static IHostApplicationBuilder AddApplicationServices(this IHostApplicationBuilder builder)
    {
        builder.AddPlatformMessaging("identity-api");
        
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            options.SerializerOptions.MaxDepth = 16;
        });
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<IdentityExceptionHandler>();
        builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, context, ct) => { document.Servers = [new() { Url = "/" }]; return Task.CompletedTask; }));
        builder.Services.AddSorteBearer(builder.Configuration);
        builder.Services.AddSocialAuthentication(builder.Configuration);
        builder.Services.AddScoped<HumanVerification>();
        builder.Services.AddHttpClient("recaptcha", client => client.Timeout = TimeSpan.FromSeconds(4)).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        builder.Services.AddApiGuardrails(builder.Configuration);
        builder.Services.AddDbContextFactory<IdentityDbContext>(options => options.UseNpgsql(
            builder.Configuration.GetConnectionString("identitydb") ?? throw new InvalidOperationException("Identity database connection is required.")));
        builder.Services.AddPlatformOutbox<IdentityDbContext>("identitydb");
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<PasswordHasher>();
        builder.Services.AddSingleton<TokenIssuer>();
        builder.Services.AddScoped<AccountService>();
        builder.Services.AddScoped<PermissionResolver>();
        builder.Services.AddScoped<TenantService>();
        builder.Services.AddScoped<IntegrationCredentialService>();
        builder.Services.AddScoped<IBasicCredentialVerifier, LocalBasicCredentialVerifier>();
        var keyPath = builder.Configuration["Identity:DataProtectionKeysPath"] ?? Path.Combine(builder.Environment.ContentRootPath, ".identity-keys");

        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("Sorte.Identity").PersistKeysToFileSystem(new DirectoryInfo(keyPath));

        var certificatePath = builder.Configuration["Identity:KeyEncryptionCertificatePath"];

        if (certificatePath is not null)
            dataProtection.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(certificatePath, builder.Configuration["Identity:KeyEncryptionCertificatePassword"]));

        else if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("Production identity requires a certificate to protect persisted Data Protection keys.");

        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<TokenIssuer>((options, issuer) =>
        {
            options.MetadataAddress = "";
            options.TokenValidationParameters.IssuerSigningKey = issuer.PublicKey;
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var db = context.HttpContext.RequestServices.GetRequiredService<IdentityDbContext>();
                    var id = context.Principal!.UserId();
                    var user = await db.Users.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, context.HttpContext.RequestAborted);
                    if (user is null || user.Disabled ||
                        user.TenantId?.ToString() != context.Principal!.FindFirst("tenant_id")?.Value ||
                        user.IsSystemAdmin != context.Principal.IsSystemAdmin() ||
                        context.Principal.FindFirst("permission_version")?.Value != user.PermissionVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        context.Fail("Account access changed. Refresh or sign in again.");
                }
            };
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("signup", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
            options.AddPolicy("identity", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ =>
                new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        builder.Services.AddSingleton<IEndpointModule, AccountEndpoints>();
        builder.Services.AddSingleton<IEndpointModule, SystemWorkspaceEndpoints>();
        builder.Services.AddSingleton<IEndpointModule, TenantEndpoints>();
        builder.Services.AddSingleton<IEndpointModule, AppPrincipalEndpoints>();

        return builder;

    }
}
