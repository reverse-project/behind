using Behind.Common;

namespace Behind.Core.Domain;

public static class NewsScheduleExtensions
{
    extension(Option<DateTimeOffset> startAt)
    {
        public NewsStatus StatusAt(Option<DateTimeOffset> endAt, DateTimeOffset now) =>
            startAt.Match(() => false, start => start > now)
                ? NewsStatus.Scheduled
                : endAt.Match(() => false, end => end <= now) ? NewsStatus.Expired : NewsStatus.Live;

        public bool IsValidSchedule(Option<DateTimeOffset> endAt) =>
            endAt.Match(
                () => true,
                end => startAt.Match(() => false, start => end > start));
    }
}
