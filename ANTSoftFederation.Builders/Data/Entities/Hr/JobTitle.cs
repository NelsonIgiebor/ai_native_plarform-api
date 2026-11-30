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

    public string[]? CoverJobTitles { get; set; } = null;

    public bool? ExcludeFromDailyMail { get; set; } = false;
     

    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }
     
    public ICollection<Personnel> Personnels { get; set; } = new List<Personnel>();

}
