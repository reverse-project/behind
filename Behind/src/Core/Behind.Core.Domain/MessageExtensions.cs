using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public static class MessageExtensions
{
    private static readonly IReadOnlyDictionary<string, MessageLevel> Levels =
        Enum.GetValues<MessageLevel>().ToDictionary(level => level.Key, level => level, StringComparer.OrdinalIgnoreCase);

    extension(MessageLevel level)
    {
        public string Key => level.ToString().ToLowerInvariant();
    }

    extension(Option<string> key)
    {
        public Option<MessageLevel> ToMessageLevel() =>
            key.Match(
                () => None,
                value => Levels.TryGetValue(value.Trim(), out var level) ? Some(level) : None);
    }

    extension(Option<DateTimeOffset> startsAt)
    {
        public bool IsValidMessageSchedule(Option<DateTimeOffset> endsAt) =>
            startsAt.Match(() => true, start => endsAt.Match(() => true, end => end > start));

        public bool IsMessageLiveAt(Option<DateTimeOffset> endsAt, DateTimeOffset now) =>
            startsAt.Match(() => true, start => start <= now)
            && endsAt.Match(() => true, end => end > now);
    }

    extension(Message message)
    {
        public bool HasValidSchedule =>
            message.StartsAt.ToOption().IsValidMessageSchedule(message.EndsAt.ToOption());

        public bool IsLiveAt(DateTimeOffset now) =>
            message.StartsAt.ToOption().IsMessageLiveAt(message.EndsAt.ToOption(), now);
    }
}
