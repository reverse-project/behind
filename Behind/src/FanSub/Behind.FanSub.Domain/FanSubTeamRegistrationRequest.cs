namespace Behind.FanSub.Domain;

public enum FanSubTeamRegistrationStatus
{
    Pending,
    Approved,
    Rejected
}

public sealed record FanSubTeamRegistrationRequest(
    Guid SubmittedBy,
    FanSubTeamRegistrationStatus Status)
{
    public const string EntityType = nameof(FanSubTeamRegistrationRequest);
    public const int MaxDecisionNoteLength = 2_000;
}
