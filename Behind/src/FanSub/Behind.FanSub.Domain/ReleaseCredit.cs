namespace Behind.FanSub.Domain;

public enum ReleaseCreditScope
{
    IntellectualProperty,
    Work,
    WorkUnit,
    Release
}

public sealed record ReleaseCredit(
    string PersonName,
    string Position,
    ReleaseCreditScope Scope)
{
    public const string EntityType = nameof(ReleaseCredit);
    public const int MaxPersonNameLength = 200;
    public const int MaxPositionLength = 100;
}
