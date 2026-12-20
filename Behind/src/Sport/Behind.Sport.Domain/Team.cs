using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record Team(
    string Name,
    string? ShortName,
    string? City,
    string? Country,
    int? FoundedYear,
    string? Description)
{
    public Discipline Discipline { get; init; } = null!;

    public const string EntityType = nameof(Team);
    public const int MaxNameLength = 150;
    public const int MaxShortNameLength = 20;
    public const int MaxCityLength = 100;
    public const int MaxCountryLength = 100;
    public const int MaxDescriptionLength = 2_000;
    public const int MinFoundedYear = 1800;
    public const int MaxFoundedYear = 2200;

}
