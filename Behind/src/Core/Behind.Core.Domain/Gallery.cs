namespace Behind.Core.Domain;

public sealed record Gallery(string Title, string Description)
{
    public const string EntityType = nameof(Gallery);
    public const int MaxTitleLength = 200;
    public const int MaxDescriptionLength = 20_000;
    public const int MaxItems = 500;

}

public sealed record GalleryItem(string Description)
{
    public const string EntityType = nameof(GalleryItem);
    public const int MaxDescriptionLength = 2_000;

}
