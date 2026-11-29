namespace SorteFederation.Builders.Data.Entities.Hr;

public class VacationApprovalStep: BuilderEntity
{   
    public Guid VacationId { get; set; }
    [ForeignKey(nameof(VacationId))]
    public virtual Vacation VacationRequest { get; set; } = null!;

    public Guid ApproverId { get; set; }
    [ForeignKey(nameof(ApproverId))]
    public virtual Personnel Approver { get; set; } = null!;

    public ApprovalStatusEnum Status { get; set; } = ApprovalStatusEnum.Pending;
    
    public DateTime? ActionDate { get; set; }

    public string? Comments { get; set; }
    
    public int StepOrder { get; set; }

}
