namespace Behind.Core.Domain;

public sealed record Carousel(int IntervalSeconds)
{
    public const string EntityType = nameof(Carousel);
}

public sealed record CarouselSlide(string Caption, string LinkUrl)
{
    public const string EntityType = nameof(CarouselSlide);
    public const int MaxCaptionLength = 1_000;
    public const int MaxLinkUrlLength = 2_000;
}
