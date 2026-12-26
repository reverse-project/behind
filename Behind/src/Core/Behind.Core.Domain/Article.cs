namespace Behind.Core.Domain;

public sealed record Article(string Title, string Summary, string Content)
{
    public const string EntityType = nameof(Article);
    public const int MaxTitleLength = 200;
    public const int MaxSummaryLength = 20_000;
    public const int MaxContentLength = 1_000_000;
}

public sealed record ArticleCategory(string Name)
{
    public const string EntityType = nameof(ArticleCategory);
    public const int MaxNameLength = 100;
}
