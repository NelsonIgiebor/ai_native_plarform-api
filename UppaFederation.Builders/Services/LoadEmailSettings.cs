using UppaFederation.Shared.Models;

namespace UppaFederation.Builders.Services;

public class LoadEmailSettings
{
    private readonly IServiceScopeFactory _scopeFactory;

    public LoadEmailSettings(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    /// <summary>
    /// Loads the SMTP email settings for a tenant.
    /// </summary>
    /// <param name="tenantId">The identifier of the tenant whose SMTP configuration will be loaded.</param>
    /// <returns>The tenant SMTP settings, or default email settings when no configuration exists.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tenantId"/> is <see cref="Guid.Empty"/>.</exception>
    public async Task<EmailSettings> EmailSettingAsync(Guid tenantId)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("Tenant id is required to load SMTP configuration.", nameof(tenantId));
        using var serviceScope = _scopeFactory.CreateScope();
        var context = serviceScope.ServiceProvider.GetRequiredService<BuilderDbContext>();
        var smtp = await context.TenantSmtpConfigurations.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(configuration => configuration.TenantId == tenantId);
        return smtp is null ? new EmailSettings() : new EmailSettings
        {
            Host = smtp.Host,
            Port = smtp.Port,
            From = smtp.From,
            DisplayName = smtp.DisplayName,
            UserName = smtp.UserName,
            Password = smtp.Password,
            EnableSsl = smtp.EnableSsl,
            UseStartTls = smtp.UseStartTls
        };

    }
}
