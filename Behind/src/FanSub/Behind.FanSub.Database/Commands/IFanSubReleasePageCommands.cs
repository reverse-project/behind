using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubReleasePageCommands
{
    Task<ReleasePageUploadResult> Upload(
        Guid releaseId,
        long releaseVersion,
        Guid teamId,
        Guid uploaderAccountId,
        string fileName,
        byte[] image,
        long maximumBytes,
        long maximumPixels,
        CancellationToken cancellationToken = default);

    Task<ReleasePageImportResult> Import(
        Guid releaseId,
        long releaseVersion,
        Guid teamId,
        Guid uploaderAccountId,
        IReadOnlyList<ReleasePageImportFile> pages,
        long maximumPageBytes,
        long maximumExpandedBytes,
        int maximumPages,
        long maximumPixels,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Reorder(
        Guid releaseId,
        long releaseVersion,
        IReadOnlyList<ReleasePageOrderItem> pages,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> ReorderLegacy(
        Guid releaseId,
        long releaseVersion,
        IReadOnlyList<Guid> pageIds,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> DeleteDraftPage(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> DeleteDraftPageObserved(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> DeleteDraftPageLegacy(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RestoreDraftPage(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RestoreDraftPageObserved(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default);

    Task<HardDeleteResult> HardDeletePage(
        Guid releaseId,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<HardDeleteResult> HardDeletePageObserved(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default);
}
