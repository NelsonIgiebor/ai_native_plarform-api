
namespace SorteFederation.ANTApplications.DTOs;

public class CreateCompanyDto : BaseCreateDto
{
    public required string Name { get; set; }
    public required string ContactPersonEmailAddress { get; set; }
    public string? ContactPersonName { get; set; }
    public string? ContactPersonTelephoneNo { get; set; }
    public string? RegistrationNo { get; set; }
    public string? TaxOfficeName { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public string? LogoUrl { get; set; }
    public bool? IsIntegrator { get; set; } = false;
}

public class UpdateCompanyDto : BaseUpdateDto
{
    public required string Name { get; set; }
    public string? ContactPersonName { get; set; }
    public required string ContactPersonEmailAddress { get; set; }
    public string? ContactPersonTelephoneNo { get; set; }
    public string? RegistrationNo { get; set; }
    public string? TaxOfficeName { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public bool? IsIntegrator { get; set; }
}

public class CompanyDto : BaseDto
{
    public required string Name { get; set; }
    public string? ContactPersonName { get; set; }
    public string? ContactPersonEmailAddress { get; set; }
    public string? ContactPersonTelephoneNo { get; set; }
    public string? RegistrationNo { get; set; }
    public string? TaxOfficeName { get; set; }
    public string? TaxNumber { get; set; }
    public string? Address { get; set; }
    public string? LogoUrl { get; set; }
    public bool? IsIntegrator { get; set; } = false;
}

public class CompanyListDto : BaseListDto
{
    public required string Name { get; set; }
    public string? LogoUrl { get; set; }
    public string? ContactPersonName { get; set; }
    public string? RegistrationNo { get; set; }
    public List<CompanyApplicationSummaryDto> Applications { get; set; } = [];
    public CompanySubscriptionPlanDto? SubscriptionPlan { get; set; }
}

public sealed class CompanyApplicationSummaryDto
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public DateOnly? ContractDate { get; set; }
    public DateOnly? InstallationDate { get; set; }
}

public sealed class CompanySubscriptionPlanDto
{
    public required string Name { get; set; }
    public string? Description { get; set; }
}
