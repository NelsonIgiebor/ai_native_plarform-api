namespace SorteFederation.Builders.Data.Entities.Hr;

public class Personnel: BuilderEntity
{
    [Required]
    [EncryptColumn]
    public string Name { get; set; }

    [EncryptColumn]
    public string Code { get; set; } 

    public string PersonnelCode { get; set; } 
     
    public DateTime? HiredDate { get; set; } = null;   
    public bool? AlwaysAllowAccess { get; set; } = false;
    public DateTime? DateOfBirth { get; set; } = null;

    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }

    public Guid? DepartmentId { get; set; }
    [ForeignKey(nameof(DepartmentId))]
    public virtual Department Department { get; set; }

    public Guid? JobTitleId { get; set; }
    [ForeignKey(nameof(JobTitleId))]
    public virtual JobTitle JobTitle { get; set; }
    public DateTimeOffset? BlackListedDate { get; set; }

    public Guid? ManagerId { get; set; }
    [ForeignKey(nameof(ManagerId))]
    public virtual Personnel PersonnelManager { get; set; }
     
    [EncryptColumn]
    public string? EmailAddress { get; set; }

    public bool? AllowMobileAccess { get; set; } = false;

    [EncryptColumn]
    public string? MobilePassword { get; set; }
      
    public string PhotoUrl { get; set; } 

    [EncryptColumn]
    public string? JobTerminationNote { get; set; }

    public string[]? VacationApprovalList { get; set; }

    public string[]? AdvanceApprovalList { get; set; }

    [EncryptColumn]
    public string? TelephoneNo { get; set; } = string.Empty;

    public StaffCollarTypeEnum? StaffCollarType { get; set; } = StaffCollarTypeEnum.None;

    public string PlaceOfBirth { get; set; } 

    public string HomeAddress { get; set; }

}
