using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public enum NewsStatus
{
    Scheduled,
    Live,
    Expired
}

public sealed record News(
    string Title,
    string Summary,
    string Content,
    Option<DateTimeOffset> StartAt,
    Option<DateTimeOffset> EndAt,
    bool Highlighted = false)
{
    public const string EntityType = nameof(News);
    public const int MaxTitleLength = 200;
    public const int MaxSummaryLength = 20_000;
    public const int MaxContentLength = 1_000_000;

    public News(string title, string summary, string content, bool highlighted)
        : this(title, summary, content, None, None, highlighted)
    {
    }
}

public sealed record NewsCategory(string Name)
{
    public const string EntityType = nameof(NewsCategory);
    public const int MaxNameLength = 100;

}

public sealed record NewsComment(string Content, bool IsAnonymous = false)
{
    public const string EntityType = nameof(NewsComment);
    public const int MaxContentLength = 2_000;

}
