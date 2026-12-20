using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record Discipline(string Name, string Slug)
{
    public const string EntityType = nameof(Discipline);
    public const int MaxNameLength = 100;
    public const int MaxSlugLength = 50;

}
