
using EntityFrameworkCore.AutoHistory.Attributes;

namespace SorteFederation.Builders.Data.Entities.Hr;

[ExcludeFromHistory]
public class DepartmentShift : BuilderEntity
{
    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }
    public Guid? DepartmentId { get; set; }
    [ForeignKey(nameof(DepartmentId))]
    public virtual Department Department { get; set; }
    public StaffCollarTypeEnum? StaffCollarType { get; set; } = StaffCollarTypeEnum.None;
    public Guid? ScheduleId { get; set; }
    [ForeignKey(nameof(ScheduleId))]
    public virtual Schedule Schedule { get; set; }

    public bool Monday { get; set; } = true;
    public bool Tuesday { get; set; } = true;
    public bool Wednesday { get; set; } = true;
    public bool Thursday { get; set; } = true;
    public bool Friday { get; set; } = true;
    public bool Saturday { get; set; } = true;
    public bool Sunday { get; set; } = true;

}
