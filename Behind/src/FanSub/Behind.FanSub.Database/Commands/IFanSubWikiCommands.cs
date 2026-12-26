using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Commands;

public enum VersionedWikiLifecycleResult
{
    Applied,
    NotFound,
    VersionConflict,
    Rejected
}

public interface IFanSubWikiCommands
{
    Task<VersionedSaveResult> Create(WikiPageDraft draft, CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Update(
        Guid id, long expectedVersion, WikiPageDraft draft, CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Publish(Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<VersionedWikiLifecycleResult> Delete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<VersionedWikiLifecycleResult> Restore(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<VersionedWikiLifecycleResult> HardDelete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<VersionedWikiLifecycleResult> DeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default);

    Task<VersionedWikiLifecycleResult> RestoreObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default);

    Task<VersionedWikiLifecycleResult> HardDeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default);

    Task<bool> Delete(Guid id, CancellationToken cancellationToken = default);

    Task<bool> Restore(Guid id, CancellationToken cancellationToken = default);

    Task<HardDeleteResult> HardDelete(Guid id, CancellationToken cancellationToken = default);
}
