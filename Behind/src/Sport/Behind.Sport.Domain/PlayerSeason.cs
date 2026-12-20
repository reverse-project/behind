using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record PlayerSeason(
    int? ShirtNumber)
{
    public Player Player { get; init; } = null!;
    public Season Season { get; init; } = null!;
    public Team Team { get; init; } = null!;

    public const string EntityType = nameof(PlayerSeason);
    public const int MinShirtNumber = 0;
    public const int MaxShirtNumber = 999;

}
