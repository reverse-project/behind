namespace Behind.FanSub.Domain;

public enum FanSubReleaseSubmissionStatus
{
    Pending,
    ChangesRequested,
    Approved,
    Rejected
}

public sealed record FanSubReleaseSubmission(
    Guid SubmittedBy,
    FanSubReleaseSubmissionStatus Status)
{
    public const string EntityType = nameof(FanSubReleaseSubmission);
    public const int MaxDecisionNoteLength = 2_000;
}
