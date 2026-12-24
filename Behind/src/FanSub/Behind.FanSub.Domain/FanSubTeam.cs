using System.Collections.Immutable;
using System.Linq;

namespace Behind.FanSub.Domain;

public sealed record FanSubTeam(
    string FullName,
    string ShortCode,
    ImmutableArray<string> Members,
    string Description,
    ImmutableArray<FanSubTeamMemberStatus>? MemberStatuses = null)
{
    public const string EntityType = nameof(FanSubTeam);
    public const int MaxFullNameLength = 200;
    public const int MaxShortCodeLength = 32;
    public const int MaxMemberNameLength = 120;
    public const int MaxMembers = 100;
    public const int MaxWebsiteUrlLength = 2_048;
    public const int MaxDescriptionLength = 2_000;
}

public enum FanSubTeamMemberStatus
{
    Active,
    Inactive
}

public sealed record FanSubTeamMember(
    string Name,
    FanSubTeamMemberStatus Status);
