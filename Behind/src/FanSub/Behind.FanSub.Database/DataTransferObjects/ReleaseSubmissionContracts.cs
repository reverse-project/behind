using Behind.Common;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record FanSubReleaseSubmissionDraft(
    Guid ReleaseId,
    long ReleaseVersion,
    Guid SubmitterTeamId,
    Guid SubmittedBy,
    FanSubReleaseSubmissionStatus Status,
    Option<Guid> ReviewedBy,
    Option<DateTimeOffset> ReviewedAt,
    Option<string> DecisionNote);

public sealed record FanSubReleaseSubmissionListing(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    Guid WorkUnitId,
    string WorkUnitName,
    Guid WorkId,
    string WorkName,
    string Locale,
    ReleaseStatus ReleaseStatus,
    string ReleaseDescription,
    Guid SubmitterTeamId,
    long SubmitterTeamVersion,
    string SubmitterTeamFullName,
    string SubmitterTeamShortCode,
    Guid SubmittedBy,
    FanSubReleaseSubmissionStatus Status,
    Option<Guid> ReviewedBy,
    Option<DateTimeOffset> ReviewedAt,
    Option<string> DecisionNote,
    bool IsCurrentDraft);
