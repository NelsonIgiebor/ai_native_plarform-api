using SorteFederation.Shared.Models;

namespace SorteFederation.Builders.Services;

public class LoadEmailSettings
{
    private readonly IServiceScopeFactory _scopeFactory;

    public LoadEmailSettings(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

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
