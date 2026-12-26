namespace Behind.Core.Domain;

public sealed record DownloadFolder(string Slug, string DisplayName)
{
    public const string EntityType = nameof(DownloadFolder);
    public const int MaxSlugLength = 100;
    public const int MaxDisplayNameLength = 200;

}

public sealed record Download(string DisplayName)
{
    public const string EntityType = nameof(Download);
    public const int MaxDisplayNameLength = 200;

}
