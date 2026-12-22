using Behind.Common.Database;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubReleaseCompletionCommands
{
    Task<(VersionedSaveResult Result, bool Published)> Complete(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId, bool canModerate,
        int maximumPageBytes, long maximumArchiveBytes, CancellationToken cancellationToken = default);
}
