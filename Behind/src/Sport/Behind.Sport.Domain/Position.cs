using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record Position(
    string Name,
    string Abbreviation,
    int SortOrder)
{
    public Discipline Discipline { get; init; } = null!;

    public const string EntityType = nameof(Position);
    public const int MaxNameLength = 100;
    public const int MaxAbbreviationLength = 10;

}
