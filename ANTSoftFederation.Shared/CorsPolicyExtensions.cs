
namespace SorteFederation.Shared;

public static class CorsPolicyExtensions
{
    public static void ConfigureCorsPolicy(this IServiceCollection services, params string[] allowedOrigins)
    {
        services.AddCors(opt => opt.AddPolicy("SortePolicy", builder =>
        {
            builder.AllowAnyMethod().AllowAnyHeader();
            if (allowedOrigins.Length > 0)
                builder.WithOrigins(allowedOrigins);
            else
                builder.SetIsOriginAllowed(origin => Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback);
        }));
    }
}
