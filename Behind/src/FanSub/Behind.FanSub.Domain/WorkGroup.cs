namespace Behind.FanSub.Domain;

public sealed record WorkGroup(string Name, int Position)
{
    public const string EntityType = nameof(WorkGroup);
    public const int MaxNameLength = 200;
}
