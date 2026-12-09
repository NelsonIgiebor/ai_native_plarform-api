 
namespace UppaFederation.ANTApplications.DTOs;

public class CreateProjectApplicationDto : BaseCreateDto
{
    public required string Name { get; set; }
    public string DefaultTheme { get; set; } = string.Empty;
    public string DefaultLanguage { get; set; } = string.Empty;
    public string GlobalFontSize { get; set; } = string.Empty;
    public string ThemeColors { get; set; } = string.Empty;
    public string Descriptions { get; set; } = string.Empty;
    public string AppKey { get; set; } = string.Empty;
    public string RealmKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string DbVersion { get; set; } = string.Empty;
    public string AppLogo { get; set; } = string.Empty;
    public string KeySalt { get; set; } = string.Empty;
    public string AllowCrossOrigin { get; set; } = string.Empty;
    public string ConnectionString { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; } = DatabaseType.PostgreSQL;
}

public class UpdateProjectApplicationDto : BaseUpdateDto
{
    public required string Name { get; set; }
    public string DefaultTheme { get; set; } = string.Empty;
    public string DefaultLanguage { get; set; } = string.Empty;
    public string GlobalFontSize { get; set; } = string.Empty;
    public string ThemeColors { get; set; } = string.Empty;
    public string Descriptions { get; set; } = string.Empty;
    public string AppKey { get; set; } = string.Empty;
    public string RealmKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string DbVersion { get; set; } = string.Empty;
    public string AppLogo { get; set; } = string.Empty;
    public string KeySalt { get; set; } = string.Empty;
    public string AllowCrossOrigin { get; set; } = string.Empty;
    public string ConnectionString { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; } = DatabaseType.PostgreSQL;
}

public class ProjectApplicationDto : BaseDto
{
    public required string Name { get; set; }
    public string DefaultTheme { get; set; } = string.Empty;
    public string DefaultLanguage { get; set; } = string.Empty;
    public string GlobalFontSize { get; set; } = string.Empty;
    public string ThemeColors { get; set; } = string.Empty;
    public string Descriptions { get; set; } = string.Empty;
    public string AppKey { get; set; } = string.Empty;
    public string RealmKey { get; set; } = string.Empty;
    public string DbVersion { get; set; } = string.Empty;
    public string AppLogo { get; set; } = string.Empty;
    public string AllowCrossOrigin { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; } = DatabaseType.PostgreSQL;
    public List<ProjectApplicationModuleDto> Modules { get; set; } = [];
    public List<ProjectApplicationMenuDto> Menus { get; set; } = [];
    public List<ProjectApplicationIntegrationDto> Integrations { get; set; } = [];
    public List<ProjectApplicationVersionDto> Versions { get; set; } = [];
}

public sealed class ProjectApplicationModuleDto
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Descriptions { get; set; }
    public bool IsActive { get; set; }
}

public sealed class ProjectApplicationMenuDto
{
    public Guid Id { get; set; }
    public required string Title { get; set; }
    public string? SubTitle { get; set; }
    public string? Link { get; set; }
    public string? Icon { get; set; }
    public int? Order { get; set; }
}

public sealed class ProjectApplicationIntegrationDto
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public required string CompanyName { get; set; }
    public bool HasApplicationKey { get; set; }
    public bool HasSecretKey { get; set; }
    public bool IsActive { get; set; }
}

public sealed class ProjectApplicationVersionDto
{
    public Guid Id { get; set; }
    public required string Version { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class ProjectApplicationListDto : BaseListDto
{
    public required string Name { get; set; }
    public string Descriptions { get; set; } = string.Empty;
    public string AppKey { get; set; } = string.Empty;
    public string DbVersion { get; set; } = string.Empty;
}
