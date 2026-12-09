 
namespace UppaFederation.ANTApplications.Services;

public class CompanyService : BaseService, ICompanyService
{
    private const long MaxCompanyLogoBytes = 5 * 1024 * 1024;
    private readonly UppaPortalDbContext _context;
    private readonly IRealtimeEventBus _eventBus;
    private readonly IWebHostEnvironment _environment;
    private readonly ISecurityService _securityService;

    public CompanyService(UppaPortalDbContext context, IRealtimeEventBus eventBus, IWebHostEnvironment environment,
        ISecurityService securityService)
    {
        _context = context;
        _eventBus = eventBus;
        _environment = environment;
        _securityService = securityService;
    }

    public async Task<(IEnumerable<CompanyListDto> Companies, int TotalCount)> GetCompaniesAsync(int page = 1, int pageSize = 10, string? search = null, Guid? scopedCompanyId = null)
    {
        var query = _context.Companies.AsQueryable();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        if (scopedCompanyId.HasValue)
            query = query.Where(company => company.Id == scopedCompanyId.Value);

        // Apply search filter if provided
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(c => c.Name.Contains(search));
        }

        // Get total count before pagination
        var totalCount = await query.CountAsync();

        // Apply pagination
        var companies = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CompanyListDto
            {
                Id = c.Id,
                Name = c.Name,
                LogoUrl = c.LogoUrl,
                ContactPersonName = c.ContactPersonName,
                RegistrationNo = c.RegistrationNo,
                CreatedAt = c.CreatedAt, 
                UpdatedAt = c.UpdatedAt,
                IsActive = c.RecordState == RecordState.Active,
                Applications = c.CompanyApplications
                    .Select(application => new CompanyApplicationSummaryDto
                    {
                        Id = application.Id,
                        Name = application.Application.Name,
                        ContractDate = application.ContractDate,
                        InstallationDate = application.InstallationDate
                    })
                    .ToList(),
                SubscriptionPlan = _context.TenantSubscriptions
                    .Where(subscription => subscription.PortalTenantId == c.Id
                        && subscription.Status == TenantSubscriptionStatus.Active
                        && subscription.StartsOn <= today
                        && subscription.EndsOn >= today)
                    .OrderByDescending(subscription => subscription.StartsOn)
                    .Select(subscription => new CompanySubscriptionPlanDto
                    {
                        Name = subscription.PlanName,
                        Description = subscription.Plan.Description
                    })
                    .FirstOrDefault()
            })
            .ToListAsync();

        return (companies, totalCount);
    }

    public async Task<CompanyDto?> GetCompanyByIdAsync(Guid id)
    {
        var company = await _context.Companies
            .Where(c => c.Id == id)
            .Select(c => new CompanyDto
            {
                Id = c.Id,
                Name = c.Name,
                ContactPersonName = c.ContactPersonName,
                ContactPersonEmailAddress = c.ContactPersonEmailAddress,
                ContactPersonTelephoneNo = c.ContactPersonTelephoneNo,
                RegistrationNo = c.RegistrationNo,
                TaxOfficeName = c.TaxOfficeName,
                TaxNumber = c.TaxNumber,
                Address = c.Address,
                LogoUrl = c.LogoUrl,
                IsIntegrator = c.IsIntegrator,
                
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
                CreatedBy = c.CreatedBy,
                UpdatedBy = c.UpdatedBy,
                IsActive = c.RecordState == RecordState.Active
            })
            .FirstOrDefaultAsync();

        if (company is null) return null;

        company.Applications = await _context.CompanyApplications.AsNoTracking()
            .Where(item => item.CompanyId == id)
            .OrderBy(item => item.Application.Name)
            .Select(item => new CompanyApplicationDetailDto
            {
                Id = item.Id,
                ApplicationId = item.ApplicationId,
                Name = item.Application.Name,
                ContractDate = item.ContractDate,
                InstallationDate = item.InstallationDate,
                VersionCount = _context.CompanyAppVersions.Count(version => version.CompanyAppId == item.Id),
                LicenceCount = _context.CompanyApplicationLicences.Count(licence => licence.CompanyId == id && licence.ApplicationId == item.ApplicationId)
            })
            .ToListAsync();

        company.Subscriptions = await _context.TenantSubscriptions.AsNoTracking()
            .Where(subscription => subscription.PortalTenantId == id)
            .OrderByDescending(subscription => subscription.StartsOn)
            .Select(subscription => new CompanySubscriptionDetailDto
            {
                Id = subscription.Id,
                PlanName = subscription.PlanName,
                Status = (int)subscription.Status,
                StartsOn = subscription.StartsOn,
                EndsOn = subscription.EndsOn,
                MaxApplications = subscription.MaxApplications,
                MaxUsers = subscription.MaxUsers,
                PlanPrice = subscription.PlanPrice,
                PlanCurrency = subscription.PlanCurrency
            })
            .ToListAsync();

        return company;
    }

    public async Task<Guid> CreateCompanyAsync(CreateCompanyDto createDto)
    {
        var name = createDto.Name?.Trim();

        var contactEmail = createDto.ContactPersonEmailAddress?.Trim();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(contactEmail) ||
            !new EmailAddressAttribute().IsValid(contactEmail))
            throw new InvalidOperationException("A company name and valid contact email address are required.");

        if (await _context.Users.AnyAsync(user => user.Username == contactEmail || user.Email == contactEmail))
            throw new InvalidOperationException("A user with this contact email address already exists.");

        var tenantAdminRole = await _context.Roles.SingleOrDefaultAsync(role => role.Name == RoleNames.TenantAdmin)
            ?? throw new InvalidOperationException("The Tenant Admin role must be seeded before creating a company.");

        var strategy = _context.Database.CreateExecutionStrategy();
        var companyId = Guid.Empty;

        await strategy.ExecuteAsync(async () =>
        {
            // Retry attempts reuse this scoped DbContext. Clear entities from a failed
            // attempt so the next attempt can rebuild and save the complete unit.
            _context.ChangeTracker.Clear();

            await using var transaction = await _context.Database.BeginTransactionAsync();
            var company = new Company
            {
                Name = name,
                IsIntegrator = createDto.IsIntegrator,
                ContactPersonName = createDto.ContactPersonName?.Trim() ?? string.Empty,
                ContactPersonTelephoneNo = createDto.ContactPersonTelephoneNo?.Trim() ?? string.Empty,
                RegistrationNo = createDto.RegistrationNo?.Trim() ?? string.Empty,
                TaxOfficeName = createDto.TaxOfficeName?.Trim() ?? string.Empty,
                TaxNumber = createDto.TaxNumber?.Trim() ?? string.Empty,
                Address = createDto.Address?.Trim() ?? string.Empty,
                LogoUrl = createDto.LogoUrl?.Trim() ?? string.Empty,
                ContactPersonEmailAddress = contactEmail,
                CreatedBy = createDto.CreatedBy
            };

            var salt = _securityService.GetpasswordSalt();
            var password = _securityService.GetpasswordHash(salt, "ChangeMe123!");

            _context.Companies.Add(company);
            var tenantAdmin = new User
            {
                DisplayName = name,
                Password = password,
                Salt = salt,
                Username = contactEmail,
                Email = contactEmail,
                TelePhone = string.Empty,
                CompanyId = company.Id,
                EmailVerified = false,
                IsSystemAccount = false,
                ChangePasswordOnFirstLogin = true,
                CreatedBy = createDto.CreatedBy
            };
            _context.Users.Add(tenantAdmin);
            _context.UserRoles.Add(new UserRole { UserId = tenantAdmin.Id, RoleId = tenantAdminRole.Id });

            // Grant access to company applications that already exist. Company
            // application links added later are handled by CompanyApplicationService.
            var existingCompanyApplicationIds = await _context.CompanyApplications
                .Where(application => application.CompanyId == company.Id && application.RecordState == RecordState.Active)
                .Select(application => application.Id)
                .ToListAsync();
            foreach (var companyApplicationId in existingCompanyApplicationIds)
                _context.UserApplications.Add(new UserApplication
                {
                    ANTFedUserId = tenantAdmin.Id,
                    CompanyApplicationId = companyApplicationId,
                    CreatedBy = createDto.CreatedBy
                });

            // User permissions are included in the login token so this tenant
            // administrator receives every permission currently defined by Portal.
            var permissionIds = await _context.Permissions
                .Where(permission => permission.RecordState == RecordState.Active)
                .Select(permission => permission.Id)
                .ToListAsync();
            foreach (var permissionId in permissionIds)
                _context.UserPermissions.Add(new UserPermission
                {
                    UserId = tenantAdmin.Id,
                    PermissionId = permissionId,
                    CreatedBy = createDto.CreatedBy
                });

            await _context.SaveChangesAsync(acceptAllChangesOnSuccess: false);
            await transaction.CommitAsync();
            _context.ChangeTracker.AcceptAllChanges();
            companyId = company.Id;
        });

        await PublishCompanyEventAsync(RabbitMQTopics.CompanyCreated, companyId, name);

        return companyId;
    }

    public async Task<string> UploadCompanyLogoAsync(Guid id, IFormFile file, CancellationToken cancellationToken = default)
    {
        if (file is null || file.Length == 0)
            throw new InvalidOperationException("Choose an image file to upload.");
        if (file.Length > MaxCompanyLogoBytes)
            throw new InvalidOperationException("Company logos must be 5 MB or smaller.");

        var company = await _context.Companies.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("Company not found.");

        await using var input = file.OpenReadStream();
        var signature = new byte[12];
        var bytesRead = await input.ReadAsync(signature.AsMemory(0, signature.Length), cancellationToken);
        var (extension, contentType) = GetCompanyLogoFormat(signature, bytesRead);
        if (extension is null || contentType is null)
            throw new InvalidOperationException("Upload a valid PNG, JPEG, WebP, or GIF image.");

        input.Position = 0;
        var directory = Path.Combine(_environment.ContentRootPath, "contents", "companies-logo");
        Directory.CreateDirectory(directory);

        var fileName = $"{company.Id:D}{extension}";
        var destinationPath = Path.Combine(directory, fileName);
        var temporaryPath = Path.Combine(directory, $".{company.Id:D}.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await input.CopyToAsync(output, cancellationToken);

            File.Move(temporaryPath, destinationPath, overwrite: true);
            company.LogoUrl = $"/portal/companies/{company.Id:D}/logo";
            await _context.SaveChangesAsync(cancellationToken);

            foreach (var oldExtension in new[] { ".png", ".jpg", ".webp", ".gif" })
            {
                var oldPath = Path.Combine(directory, $"{company.Id:D}{oldExtension}");
                if (!string.Equals(oldPath, destinationPath, StringComparison.OrdinalIgnoreCase) && File.Exists(oldPath))
                    File.Delete(oldPath);
            }

            return company.LogoUrl;
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public async Task<CompanyLogoFile?> GetCompanyLogoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var company = await _context.Companies.AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new { item.Id, item.LogoUrl })
            .FirstOrDefaultAsync(cancellationToken);

        if (company is null || string.IsNullOrWhiteSpace(company.LogoUrl)) return null;

        var directory = Path.Combine(_environment.ContentRootPath, "contents", "companies-logo");
        foreach (var (extension, contentType) in new[]
                 {
                     (".png", "image/png"), (".jpg", "image/jpeg"), (".webp", "image/webp"), (".gif", "image/gif")
                 })
        {
            var path = Path.Combine(directory, $"{company.Id:D}{extension}");
            if (File.Exists(path)) return new CompanyLogoFile(path, contentType);
        }

        return null;
    }

    private static (string? Extension, string? ContentType) GetCompanyLogoFormat(byte[] bytes, int length)
    {
        if (length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return (".png", "image/png");
        if (length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff)
            return (".jpg", "image/jpeg");
        if (length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return (".webp", "image/webp");
        if (length >= 6 && (bytes.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || bytes.AsSpan(0, 6).SequenceEqual("GIF89a"u8)))
            return (".gif", "image/gif");
        return (null, null);
    }

    public async Task<bool> UpdateCompanyAsync(Guid id, UpdateCompanyDto updateDto)
    {
        var name = updateDto.Name?.Trim();
        var email = updateDto.ContactPersonEmailAddress?.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email))
            throw new InvalidOperationException("A company name and valid contact email address are required.");

        var company = await _context.Companies.SingleOrDefaultAsync(item => item.Id == id);
        
        if (company == null)
            return false;

        if (await _context.Users.AnyAsync(user => user.CompanyId != id && (user.Username == email || user.Email == email)))
            throw new InvalidOperationException("A user with this contact email address already exists.");

        company.Name = name;
        company.ContactPersonName = updateDto.ContactPersonName?.Trim() ?? string.Empty;
        company.ContactPersonEmailAddress = email;
        company.ContactPersonTelephoneNo = updateDto.ContactPersonTelephoneNo?.Trim() ?? string.Empty;
        company.RegistrationNo = updateDto.RegistrationNo?.Trim() ?? string.Empty;
        company.TaxOfficeName = updateDto.TaxOfficeName?.Trim() ?? string.Empty;
        company.TaxNumber = updateDto.TaxNumber?.Trim() ?? string.Empty;
        company.Address = updateDto.Address?.Trim() ?? string.Empty;
        if (updateDto.IsIntegrator.HasValue)
            company.IsIntegrator = updateDto.IsIntegrator;
        company.UpdatedBy = updateDto.UpdatedBy;
        company.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        await PublishCompanyEventAsync(RabbitMQTopics.CompanyUpdated, company.Id, company.Name);
        return true;
    }

    public async Task<bool> DeleteCompanyAsync(Guid id)
    {
        var company = await _context.Companies.FindAsync(id);
        
        if (company == null)
            return false;

        company.RecordState = RecordState.Deleted;
        company.UpdatedAt = DateTime.UtcNow;
        
        await _context.SaveChangesAsync();
        await PublishCompanyEventAsync(RabbitMQTopics.CompanyDeleted, company.Id, company.Name);
        return true;
    }

    private Task PublishCompanyEventAsync(string eventName, Guid companyId, string name) =>
        _eventBus.PublishAsync(new RealtimeEvent
        {
            TenantId = companyId,
            EventName = eventName,
            UserFacing = false,
            Data = System.Text.Json.JsonSerializer.SerializeToElement(new { companyId, name })
        });
}
