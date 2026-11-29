
using System.Text.Json.Serialization;

namespace SorteFederation.GlobalEnums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalStatusEnum
{
    Pending = 1,
    Approved,
    Rejected
}

