 
namespace UppaFederation.ANTApplications.Services;

public class ProjectApplicationService : BaseService, IProjectApplicationService
{
    private readonly UppaPortalDbContext _context;

    public ProjectApplicationService(UppaPortalDbContext context)
    {
        _context = context;
    }

    public async Task<(IEnumerable<ProjectApplicationListDto> ProjectApplications, int TotalCount)> GetProjectApplicationsAsync(
        int page = 1,
        int pageSize = 10,
        string? search = null)
    {
        var query = _context.ProjectApplications.AsQueryable();

        // Apply search filter if provided
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(pa => pa.Name.Contains(search) || pa.Descriptions.Contains(search));
        }

        // Get total count before pagination
        var totalCount = await query.CountAsync();

        // Apply pagination
        var projectApplications = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(pa => new ProjectApplicationListDto
            {
                Id = pa.Id,
                Name = pa.Name,
                Descriptions = pa.Descriptions,
                AppKey = pa.AppKey,
                DbVersion = pa.DbVersion,
                CreatedAt = pa.CreatedAt,
                UpdatedAt = pa.UpdatedAt,
                IsActive = pa.RecordState == RecordState.Active
            })
            .ToListAsync();

        return (projectApplications, totalCount);
    }

    public async Task<ProjectApplicationDto?> GetProjectApplicationByIdAsync(Guid id)
    {
        var projectApplication = await _context.ProjectApplications
            .Where(pa => pa.Id == id)
            .Select(pa => new ProjectApplicationDto
            {
                Id = pa.Id,
                Name = pa.Name,
                DefaultTheme = pa.DefaultTheme,
                DefaultLanguage = pa.DefaultLanguage,
                GlobalFontSize = pa.GlobalFontSize,
                ThemeColors = pa.ThemeColors,
                Descriptions = pa.Descriptions,
                AppKey = pa.AppKey,
                RealmKey = pa.RealmKey,
                DbVersion = pa.DbVersion,
                AppLogo = pa.AppLogo,
                AllowCrossOrigin = pa.AllowCrossOrigin,
                DatabaseType = pa.DatabaseType,
                CreatedAt = pa.CreatedAt,
                UpdatedAt = pa.UpdatedAt,
                CreatedBy = pa.CreatedBy,
                UpdatedBy = pa.UpdatedBy,
                IsActive = pa.RecordState == RecordState.Active
            })
            .FirstOrDefaultAsync();

        if (projectApplication is null) return null;

        projectApplication.Modules = await _context.ApplicationModules.AsNoTracking()
            .Where(module => module.ApplicationId == id)
            .OrderBy(module => module.Name)
            .Select(module => new ProjectApplicationModuleDto
            {
                Id = module.Id,
                Name = module.Name,
                Descriptions = module.Descriptions,
                IsActive = module.RecordState == RecordState.Active
            })
            .ToListAsync();

        projectApplication.Menus = await _context.ApplicationMenus.AsNoTracking()
            .Where(menu => menu.ApplicationId == id && menu.RecordState == RecordState.Active)
            .OrderBy(menu => menu.Order)
            .Select(menu => new ProjectApplicationMenuDto
            {
                Id = menu.Id,
                Title = menu.Title,
                SubTitle = menu.SubTitle,
                Link = menu.Link,
                Icon = menu.Icon,
                Order = menu.Order
            })
            .ToListAsync();

        // Never return integration key material in the application detail response.
        projectApplication.Integrations = await _context.ApplicationIntegratorKeys.AsNoTracking()
            .Where(key => key.ApplicationId == id)
            .OrderBy(key => key.Company.Name)
            .Select(key => new ProjectApplicationIntegrationDto
            {
                Id = key.Id,
                CompanyId = key.CompanyId,
                CompanyName = key.Company.Name,
                HasApplicationKey = !string.IsNullOrEmpty(key.ApplicationKey),
                HasSecretKey = !string.IsNullOrEmpty(key.SecretKey),
                IsActive = key.RecordState == RecordState.Active
            })
            .ToListAsync();

        projectApplication.Versions = await _context.Set<ApplicationVersioning>().AsNoTracking()
            .Where(version => version.ApplicationId == id)
            .OrderByDescending(version => version.CreatedAt)
            .Select(version => new ProjectApplicationVersionDto
            {
                Id = version.Id,
                Version = version.Version,
                Note = version.Note,
                CreatedAt = version.CreatedAt
            })
            .ToListAsync();

        return projectApplication;
    }

    public async Task<Guid> CreateProjectApplicationAsync(CreateProjectApplicationDto createDto)
    {
        var projectApplication = new ProjectApplication
        {
            Name = createDto.Name,
            DefaultTheme = createDto.DefaultTheme,
            DefaultLanguage = createDto.DefaultLanguage,
            GlobalFontSize = createDto.GlobalFontSize,
            ThemeColors = createDto.ThemeColors,
            Descriptions = createDto.Descriptions,
            AppKey = createDto.AppKey,
            RealmKey = createDto.RealmKey,
            SecretKey = createDto.SecretKey,
            DbVersion = createDto.DbVersion,
            AppLogo = createDto.AppLogo,
            KeySalt = createDto.KeySalt,
            AllowCrossOrigin = createDto.AllowCrossOrigin,
            ConnectionString = createDto.ConnectionString,
            DatabaseType = createDto.DatabaseType,
            CreatedBy = createDto.CreatedBy
        };

        _context.ProjectApplications.Add(projectApplication);
        await _context.SaveChangesAsync();

        return projectApplication.Id;
    }

    public async Task<bool> UpdateProjectApplicationAsync(Guid id, UpdateProjectApplicationDto updateDto)
    {
        var projectApplication = await _context.ProjectApplications.FindAsync(id);
        
        if (projectApplication == null)
            return false;

        projectApplication.Name = updateDto.Name;
        projectApplication.DefaultTheme = updateDto.DefaultTheme;
        projectApplication.DefaultLanguage = updateDto.DefaultLanguage;
        projectApplication.GlobalFontSize = updateDto.GlobalFontSize;
        projectApplication.ThemeColors = updateDto.ThemeColors;
        projectApplication.Descriptions = updateDto.Descriptions;
        // These values are omitted from the edit form and must not be cleared by a normal metadata update.
        if (!string.IsNullOrWhiteSpace(updateDto.AppKey)) projectApplication.AppKey = updateDto.AppKey;
        if (!string.IsNullOrWhiteSpace(updateDto.RealmKey)) projectApplication.RealmKey = updateDto.RealmKey;
        if (!string.IsNullOrWhiteSpace(updateDto.SecretKey)) projectApplication.SecretKey = updateDto.SecretKey;
        projectApplication.DbVersion = updateDto.DbVersion;
        if (!string.IsNullOrWhiteSpace(updateDto.AppLogo)) projectApplication.AppLogo = updateDto.AppLogo;
        if (!string.IsNullOrWhiteSpace(updateDto.KeySalt)) projectApplication.KeySalt = updateDto.KeySalt;
        if (!string.IsNullOrWhiteSpace(updateDto.AllowCrossOrigin)) projectApplication.AllowCrossOrigin = updateDto.AllowCrossOrigin;
        if (!string.IsNullOrWhiteSpace(updateDto.ConnectionString)) projectApplication.ConnectionString = updateDto.ConnectionString;
        projectApplication.DatabaseType = updateDto.DatabaseType;
        projectApplication.UpdatedBy = updateDto.UpdatedBy;
        projectApplication.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteProjectApplicationAsync(Guid id)
    {
        var projectApplication = await _context.ProjectApplications.FindAsync(id);
        
        if (projectApplication == null)
            return false;

        projectApplication.RecordState = RecordState.Deleted;
        projectApplication.UpdatedAt = DateTime.UtcNow;
        
        await _context.SaveChangesAsync();
        return true;
    }

}
