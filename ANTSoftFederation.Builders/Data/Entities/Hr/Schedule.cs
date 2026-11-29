namespace SorteFederation.Builders.Data.Entities.Hr;

public class Schedule : BuilderEntity
{
    [Required]
    public string Title { get; set; }

    public DateTime Start { get; set; }

    public TimeSpan StartTime { get; set; }

    public TimeSpan EndTime { get; set; }

    public DateTime? End { get; set; }

    public TimeSpan? LunchStart { get; set; }

    public TimeSpan? LunchEnd { get; set; }

    public int? LatenessPenalty { get; set; } = null;

    public int? LatenessTolerance { get; set; } = null;

    public string Description { get; set; }

    public string Color { get; set; }

    public string Icon { get; set; }

    public bool? AllDay { get; set; } = false;

    public bool? Repeat { get; set; } = false;

    public bool? ForParticipantsGenerateQrCode { get; set; } = false;

    public RecurranceRelations? RepeatType { get; set; } = null;

    public int? RepeatEvery { get; set; }

    public string[]? RepeatOn { get; set; }

    public int? RepeatEnd { get; set; }

    public RecurranceEnum? RepeatEndType { get; set; } = null;

    public DateTime? RepeatEndOnDate { get; set; }

    public int? RepeatEndAfter { get; set; }

    [ForeignKey(nameof(TenantId))]
    public virtual Tenant Tenant { get; set; }

    public bool IsOnline { get; set; } = false;

    public string OnlineAddress { get; set; }

    public string OnlineLink { get; set; }

    [EncryptColumn]
    public string OnlineAccessKey { get; set; }

    public bool? SendMailToAllParticipants { get; set; } = true;

    public bool? SendRegistrationLinkToParticipants { get; set; } = false;

    public bool IsSecret { get; set; } = false;

    public bool AllowParticipantsNote { get; set; } = false;

    public MeetingStatus? MeetingStatus { get; set; } = null;

}

public enum MeetingStatus : byte
{
    Pending = 1,
    InSession,
    Closed,
    Cancel,
    Postpone,
    Other = 9
}
