using Behind.Common.Database;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubReleaseCommands
{
    Task<VersionedSaveResult> Discard(
        Guid releaseId,
        long expectedVersion,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Publish(
        Guid releaseId,
        long expectedVersion,
        int maximumPageBytes,
        long maximumArchiveBytes,
        CancellationToken cancellationToken = default);
}
