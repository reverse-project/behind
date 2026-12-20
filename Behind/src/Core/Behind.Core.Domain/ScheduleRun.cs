namespace Behind.Core.Domain;

public enum ScheduleRunStatus
{
    Running,
    Succeeded,
    Failed
}

public enum ScheduleRunEmail
{
    NotRequested,
    Sent,
    Failed,
    NoRecipients
}

public sealed record ScheduleRun(
    string ScheduleName,
    string Action,
    DateTimeOffset ScheduledFor,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    ScheduleRunStatus Status,
    string Summary,
    string? Link,
    ScheduleRunEmail Email,
    int Recipients)
{
    public const string EntityType = nameof(ScheduleRun);
    public const int MaxSummaryLength = 4_000;
    public const int MaxLinkLength = 2_000;
    public const int MaxEnumLength = 16;

}
