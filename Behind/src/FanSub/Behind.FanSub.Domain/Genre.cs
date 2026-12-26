namespace Behind.FanSub.Domain;

public sealed record Genre(string Name)
{
    public const string EntityType = nameof(Genre);
    public const int MaxNameLength = 100;
}
