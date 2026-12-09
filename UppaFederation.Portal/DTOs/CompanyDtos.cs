
namespace UppaFederation.ANTApplications.DTOs;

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
    public List<CompanyApplicationDetailDto> Applications { get; set; } = [];
    public List<CompanySubscriptionDetailDto> Subscriptions { get; set; } = [];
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

public sealed class CompanyApplicationDetailDto
{
    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public required string Name { get; set; }
    public DateOnly? ContractDate { get; set; }
    public DateOnly? InstallationDate { get; set; }
    public int VersionCount { get; set; }
    public int LicenceCount { get; set; }
}

public sealed class CompanySubscriptionDetailDto
{
    public Guid Id { get; set; }
    public required string PlanName { get; set; }
    public int Status { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public int MaxApplications { get; set; }
    public int MaxUsers { get; set; }
    public decimal? PlanPrice { get; set; }
    public string? PlanCurrency { get; set; }
}
