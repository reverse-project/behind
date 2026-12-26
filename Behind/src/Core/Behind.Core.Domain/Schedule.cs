using System.ComponentModel;
using System.Text.Json.Serialization;
using Behind.Common.Scheduling;
using Behind.Core.Domain.Converters;

namespace Behind.Core.Domain;

public enum ScheduleNotification
{
    Never,
    Always,
    Success,
    Failure
}

[TypeConverter(typeof(ScheduleParametersTypeConverter))]
[JsonConverter(typeof(ScheduleParametersJsonConverter))]
public sealed record ScheduleParameters(IReadOnlyDictionary<string, string> Values)
{
    public static readonly ScheduleParameters Empty = new(new Dictionary<string, string>());

    public bool Equals(ScheduleParameters? other) =>
        other is not null
        && Values.Count == other.Values.Count
        && Values.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .SequenceEqual(other.Values.OrderBy(entry => entry.Key, StringComparer.Ordinal));

    public override int GetHashCode() =>
        Values.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Aggregate(0, (hash, entry) => HashCode.Combine(hash, entry.Key, entry.Value));
}

public sealed record Schedule(
    string Name,
    CronExpression Cron,
    string Action,
    ScheduleParameters Parameters,
    bool Enabled,
    ScheduleNotification Notify)
{
    public const string EntityType = nameof(Schedule);
    public const int MaxNameLength = 200;
    public const int MaxCronLength = 200;
    public const int MaxActionLength = 100;
    public const int MaxParametersLength = 20_000;
    public const int MaxParticipantsLength = 50_000;
    public const int MaxNotifyLength = 16;

}
