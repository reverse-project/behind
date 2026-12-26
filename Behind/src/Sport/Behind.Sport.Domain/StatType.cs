using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record StatType(
    string Name,
    string Abbreviation,
    StatScope Scope,
    bool HigherIsBetter)
{
    public Discipline Discipline { get; init; } = null!;

    public const string EntityType = nameof(StatType);
    public const int MaxNameLength = 100;
    public const int MaxAbbreviationLength = 10;

}
