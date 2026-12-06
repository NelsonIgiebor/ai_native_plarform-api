
using System.Text.Json.Serialization;

namespace UppaFederation.GlobalEnums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalStatusEnum
{
    Pending = 1,
    Approved,
    Rejected
}

