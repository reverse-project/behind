using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record Season(
    string Name,
    DateOnly? StartsOn,
    DateOnly? EndsOn)
{
    public Discipline Discipline { get; init; } = null!;

    public const string EntityType = nameof(Season);
    public const int MaxNameLength = 100;

}
