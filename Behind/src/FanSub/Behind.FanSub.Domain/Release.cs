namespace Behind.FanSub.Domain;

public enum ReleaseStatus
{
    Draft,
    Published,
    Discarded,
    Reverted
}

public sealed record Release(
    string Locale,
    ReleaseStatus Status,
    string Description)
{
    public const string EntityType = nameof(Release);
    public const int MaxLocaleLength = 16;
    public const int MaxDescriptionLength = 8_000;
}

