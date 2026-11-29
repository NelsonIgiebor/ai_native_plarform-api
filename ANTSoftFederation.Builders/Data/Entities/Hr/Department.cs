namespace SorteFederation.Builders.Data.Entities.Hr;

public class Department : BuilderEntity
{
    public string Code { get; set; }

    public string Name { get; set; }

    public Guid? ManagerId { get; set; } = null;

    public string[]? EmailAddress { get; set; } = null;

    public bool? ExcludeFromTracking { get; set; } = false;

    public bool? SendDailyDurationEmail { get; set; } = false;    

    public Guid? ParentId { get; set; }
    [ForeignKey(nameof(ParentId))]
    public virtual Department ParentDepartment { get; set; }
     
    [EncryptColumn]
    public string ManagerName { get; set; }
    public ShiftMethodologyEnum? ShiftMethodology { get; set; } = ShiftMethodologyEnum.None;

    public ICollection<Personnel> Personnels { get; set; } = new List<Personnel>();

    public ICollection<DepartmentShift> DepartmentShifts { get; set; } = new List<DepartmentShift>();

}
