using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Commands;

public enum CatalogLinkLifecycleResult
{
    Applied,
    NotFound,
    VersionConflict,
    Rejected
}

public interface IFanSubCatalogLinkCommands
{
    Task<VersionedSaveResult> Create(
        CatalogLinkOwnerScope ownerScope,
        Guid ownerId,
        CatalogLinkDraft draft,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Update(
        Guid id,
        long expectedVersion,
        CatalogLinkOwnerScope ownerScope,
        Guid ownerId,
        CatalogLinkDraft draft,
        CancellationToken cancellationToken = default);

    Task<CatalogLinkLifecycleResult> Delete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<CatalogLinkLifecycleResult> Restore(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<CatalogLinkLifecycleResult> HardDelete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default);

    Task<CatalogLinkLifecycleResult> DeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default);

    Task<CatalogLinkLifecycleResult> RestoreObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default);

    Task<CatalogLinkLifecycleResult> HardDeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default);
}
