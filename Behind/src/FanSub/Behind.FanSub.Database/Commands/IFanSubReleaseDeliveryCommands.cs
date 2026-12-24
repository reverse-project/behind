using Behind.Common.Database;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubReleaseDeliveryCommands
{
    Task<VersionedSaveResult> AddLink(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId,
        string name, string address, CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> AddFile(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId,
        string fileName, byte[] content, long maximumBytes, CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Delete(
        Guid releaseId, long releaseVersion, Guid itemId, long expectedVersion,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> DeleteObserved(
        Guid releaseId,
        long releaseVersion,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RestoreObserved(
        Guid releaseId,
        long releaseVersion,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default);

    Task<HardDeleteResult> HardDeleteItem(
        Guid releaseId, Guid itemId, CancellationToken cancellationToken = default);

    Task<HardDeleteResult> HardDeleteItemObserved(
        Guid releaseId,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default);
}
