namespace Behind.FanSub.Domain;

public sealed record WorkUnit(string Name, int Position)
{
    public bool IsFiller { get; init; }
    public const string EntityType = nameof(WorkUnit);
    public const int MaxNameLength = 200;
}
