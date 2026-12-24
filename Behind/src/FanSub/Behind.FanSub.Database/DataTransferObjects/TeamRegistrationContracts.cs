using System.Collections.Immutable;
using Behind.Common;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record FanSubTeamRegistrationRequestDraft(
    Guid TeamId,
    long TeamVersion,
    Guid SubmittedBy,
    FanSubTeamRegistrationStatus Status,
    Option<Guid> ReviewedBy,
    Option<DateTimeOffset> ReviewedAt,
    Option<string> DecisionNote);

public sealed record FanSubTeamRegistrationListing(
    Guid Id,
    long Version,
    Guid TeamId,
    long TeamVersion,
    string TeamFullName,
    string TeamShortCode,
    ImmutableArray<string> TeamMembers,
    ImmutableArray<FanSubTeamMemberStatus>? TeamMemberStatuses,
    Option<string> TeamWebsiteUrl,
    string TeamDescription,
    Option<Guid> TeamLogoId,
    Guid SubmittedBy,
    FanSubTeamRegistrationStatus Status,
    Option<Guid> ReviewedBy,
    Option<DateTimeOffset> ReviewedAt,
    Option<string> DecisionNote);
