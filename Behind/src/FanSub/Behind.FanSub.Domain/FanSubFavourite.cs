namespace Behind.FanSub.Domain;

public sealed record FanSubFavourite(Guid UserId, string TargetKind, Guid TargetId);

public static class FanSubFavouriteKinds
{
    public const string IntellectualProperty = "ip";
    public const string Work = "work";
    public const string WorkUnit = "unit";

    public static bool IsValid(string kind) =>
        kind is IntellectualProperty or Work or WorkUnit;
}
