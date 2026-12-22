namespace Behind.FanSub.Domain;

public sealed record IntellectualProperty(string Name, string Description)
{
    public const string EntityType = nameof(IntellectualProperty);
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 8_000;
}
