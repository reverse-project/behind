namespace Behind.FanSub.Domain;

public enum FanSubTeamMemberAccountLinkStatus
{
    Pending,
    Approved,
    Rejected,
    RemovalPending,
    Removed
}

public enum FanSubTeamMemberAccountLinkDecision
{
    Approve,
    Reject
}

public sealed record FanSubTeamMemberAccountLink(
    Guid RequestedBy,
    FanSubTeamMemberAccountLinkStatus Status)
{
    public const string EntityType = nameof(FanSubTeamMemberAccountLink);
    public const int MaxDecisionNoteLength = 2_000;
}
