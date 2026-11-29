namespace SorteFederation.Builders.Data.Entities.Hr;

public partial class Vacation : BuilderEntity
{ 
    public DateTimeOffset StartDate { get; set; }

    public TimeSpan? StartTime { get; set; }

    public TimeSpan? EndTime { get; set; }

    public DateTimeOffset EndDate { get; set; }

    public string Descriptions { get; set; }

    public int? Duration { get; set; }

    public int? DurationInDays { get; set; }

    public double? DurationInMinutes { get; set; }

    public Guid? VacationTypeId { get; set; }
    [ForeignKey(nameof(VacationTypeId))]
    public virtual VacationsType VacationType { get; set; }

    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }

    public Guid? DepartmentId { get; set; }
    [ForeignKey(nameof(DepartmentId))]
    public virtual Department Department { get; set; }

    public Guid PersonnelId { get; set; }
    [ForeignKey(nameof(PersonnelId))]
    public virtual Personnel Personnel { get; set; }

    public Guid? JobAssignToPersonnelId { get; set; }

    public List<VacationApprovalStep> VacationApprovalSteps { get; set; } = new();
}
