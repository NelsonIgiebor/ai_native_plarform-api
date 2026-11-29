namespace SorteFederation.Builders.Data.Entities.Hr;

public class JobTitle : BuilderEntity
{
    public string Name { get; set; }

    public string Code { get; set; }

    public string ShortName { get; set; }

    public Guid? DepartmentId { get; set; }
    [ForeignKey(nameof(DepartmentId))]
    public virtual Department Department { get; set; }

    public string JobSpecifications { get; set; }

    public bool? ExcludeFromTracking { get; set; } = false;

    public bool? ExcludeFromDailyMail { get; set; } = false;

    public bool? ApplyPenalty { get; set; } = false;

    public bool? ApplyScore { get; set; } = true;

    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }
     
    public ICollection<Personnel> Personnels { get; set; } = new List<Personnel>();

}
