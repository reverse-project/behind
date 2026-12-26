namespace Behind.FanSub.Domain;

public enum WikiPageStatus
{
    Draft,
    Published
}

public sealed record WikiPage(string Title, string Body, WikiPageStatus Status)
{
    public const int MaxTitleLength = 200;
    public const int MaxBodyLength = 100_000;
    public const int MaxArticleUrlLength = 2_048;
}
