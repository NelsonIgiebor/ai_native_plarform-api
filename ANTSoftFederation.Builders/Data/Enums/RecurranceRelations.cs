namespace SorteFederation.Builders.Data.Enums;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurranceRelations : byte
{
    Daily = 1,
    Weekly,
    Monthly,
    Yearly
}

