using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubTeamRegistrationCommands
{
    Task<FanSubTeamRegistrationSubmissionResult> Submit(
        FanSubTeamDraft team,
        Guid submitterId,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Review(
        Guid requestId,
        long expectedVersion,
        Guid reviewerId,
        FanSubTeamRegistrationStatus decision,
        Option<string> note,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RequestCurrentProfileReview(
        Guid requestId,
        long expectedVersion,
        Guid submitterId,
        CancellationToken cancellationToken = default);
}

public abstract record FanSubTeamRegistrationSubmissionResult
{
    public sealed record Submitted(
        VersionedKey<Guid> Team,
        VersionedKey<Guid> Request) : FanSubTeamRegistrationSubmissionResult;

    public sealed record Rejected(string Reason) : FanSubTeamRegistrationSubmissionResult;

    public sealed record Conflict : FanSubTeamRegistrationSubmissionResult;
}
