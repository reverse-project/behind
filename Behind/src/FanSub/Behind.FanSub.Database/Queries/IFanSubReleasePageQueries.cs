using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubReleasePageQueries
{
    Task<Option<IReadOnlyList<ReleasePageListing>>> ListDraft(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default,
        DeletionState state = DeletionState.Active);

    Task<Option<ReleasePageListing>> FindDraftPage(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<Option<Option<string>>> FindDraftContentLocale(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default);

    Task<Option<PublishedReleasePageSet>> FindPublishedRelease(
        Guid releaseId,
        CancellationToken cancellationToken = default);

    Task<Option<ReleasePageListing>> FindPublishedPage(
        Guid pageId,
        CancellationToken cancellationToken = default);
}
