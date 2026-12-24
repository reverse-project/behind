using Behind.Common.Database;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubReleaseCompletionCommands
{
    Task<bool> CanPublishImmediately(
        Guid releaseId, long releaseVersion, Guid accountId, bool canModerate,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> PublishSubmitted(
        Guid releaseId, long releaseVersion, Guid accountId, bool canModerate,
        int maximumPageBytes, long maximumArchiveBytes, CancellationToken cancellationToken = default);

    Task<(VersionedSaveResult Result, bool Published)> Complete(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId, bool canModerate,
        int maximumPageBytes, long maximumArchiveBytes, CancellationToken cancellationToken = default);
}
