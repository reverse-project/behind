using Behind.Common.Database;
using Behind.Common;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubReleaseSubmissionCommands
{
    Task<VersionedSaveResult> Submit(
        Guid releaseId,
        long releaseVersion,
        Guid submitterTeamId,
        Guid submitterId,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Review(
        Guid submissionId,
        long expectedVersion,
        Guid reviewerId,
        FanSubReleaseSubmissionStatus decision,
        Option<string> note,
        CancellationToken cancellationToken = default);
}
