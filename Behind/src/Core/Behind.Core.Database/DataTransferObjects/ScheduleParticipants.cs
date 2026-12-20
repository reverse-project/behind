using System.ComponentModel;
using System.Text.Json.Serialization;
using Behind.Core.Database.Converters;

namespace Behind.Core.Database.DataTransferObjects;

public enum ScheduleParticipantKind
{
    Role,
    User,
    Email
}

public sealed record ScheduleParticipant(ScheduleParticipantKind Kind, string Value)
{
    public const int MaxValueLength = 320;
}

[TypeConverter(typeof(ScheduleParticipantsTypeConverter))]
[JsonConverter(typeof(ScheduleParticipantsJsonConverter))]
public sealed record ScheduleParticipants(IReadOnlyList<ScheduleParticipant> Items)
{
    public static readonly ScheduleParticipants Empty = new([]);

    public bool Equals(ScheduleParticipants? other) =>
        other is not null && Items.SequenceEqual(other.Items);

    public override int GetHashCode() =>
        Items.Aggregate(0, (hash, item) => HashCode.Combine(hash, item));
}
