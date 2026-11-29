namespace SorteFederation.Builders.Data.Entities.Hr;

public class VacationSetting: BuilderEntity
{
    [Required]
    public string Name { get; set; }

    [Required]
    public int StartYear { get; set; } = 1;

    [Required]
    public int EndYear { get; set; } = 5;

    [Required]
    public int Unit { get; set; }

    public int UnitInMinutes { get; set; }

}
