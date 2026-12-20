using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record Player(
    string FirstName,
    string LastName,
    DateOnly? BirthDate,
    string? Nationality,
    int? HeightCm,
    int? WeightKg,
    Side? DominantSide,
    string? Biography)
{
    public Discipline Discipline { get; init; } = null!;
    public Option<Position> Position { get; init; }

    public const string EntityType = nameof(Player);
    public const int MaxNameLength = 100;
    public const int MaxNationalityLength = 100;
    public const int MaxBiographyLength = 4_000;
    public const int MinHeightCm = 50;
    public const int MaxHeightCm = 300;
    public const int MinWeightKg = 20;
    public const int MaxWeightKg = 400;

    public string FullName => $"{FirstName} {LastName}";

}
