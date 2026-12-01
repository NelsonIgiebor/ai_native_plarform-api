 
namespace SorteFederation.ANTApplications.Services.Interfaces;

public interface ICompanyService
{
    Task<(IEnumerable<CompanyListDto> Companies, int TotalCount)> GetCompaniesAsync(int page = 1, int pageSize = 10, string? search = null, Guid? scopedCompanyId = null);
    Task<CompanyDto?> GetCompanyByIdAsync(Guid id);    
    Task<Guid> CreateCompanyAsync(CreateCompanyDto createDto);    
    Task<string> UploadCompanyLogoAsync(Guid id, IFormFile file, CancellationToken cancellationToken = default);
    Task<CompanyLogoFile?> GetCompanyLogoAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> UpdateCompanyAsync(Guid id, UpdateCompanyDto updateDto);    
    Task<bool> DeleteCompanyAsync(Guid id);
}

public sealed record CompanyLogoFile(string FilePath, string ContentType);
