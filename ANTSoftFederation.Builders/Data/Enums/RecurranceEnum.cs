namespace SorteFederation.Builders.Data.Enums;
 
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RecurranceEnum : byte
{
    Never = 1,
    On = 2,
    After = 3
}
