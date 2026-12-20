using Behind.Common;

namespace Behind.Sport.Domain;

public sealed record Stat(double Value)
{
    public Season Season { get; init; } = null!;
    public StatType StatType { get; init; } = null!;
    public Option<Player> Player { get; init; }
    public Option<Team> Team { get; init; }

    public const string EntityType = nameof(Stat);
    public const double MaxValue = 1_000_000;

}
