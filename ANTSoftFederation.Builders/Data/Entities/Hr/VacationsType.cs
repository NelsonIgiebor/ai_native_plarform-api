namespace SorteFederation.Builders.Data.Entities.Hr;

public partial class VacationsType : BuilderEntity
{
    public VacationsType()
    {
        Vacation = new HashSet<Vacation>();
    }

    [Required]
    public string Name { get; set; }

    public string ResourceId { get; set; }

    public bool? Payable { get; set; }

    public int? LeaveUnit { get; set; }

    public string Descriptions { get; set; }

    public string BackGroundColor { get; set; }

    public string ForeGroundColor { get; set; }

    public string Icon { get; set; }

    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }

    public virtual ICollection<Vacation> Vacation { get; set; }
}
