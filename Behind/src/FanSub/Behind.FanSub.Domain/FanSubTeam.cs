using System.Collections.Immutable;

namespace Behind.FanSub.Domain;

public sealed record FanSubTeam(
    string FullName,
    string ShortCode,
    ImmutableArray<string> Members,
    string Description)
{
    public const string EntityType = nameof(FanSubTeam);
    public const int MaxFullNameLength = 200;
    public const int MaxShortCodeLength = 32;
    public const int MaxMemberNameLength = 120;
    public const int MaxMembers = 100;
    public const int MaxWebsiteUrlLength = 2_048;
    public const int MaxDescriptionLength = 2_000;
}
