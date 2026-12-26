using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubWikiQueries
{
    Task<Option<WikiPageListing>> Find(Guid id, CancellationToken cancellationToken = default);

    Task<Option<WikiPageListing>> FindPublished(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<WikiPageListing>> List(
        ListRequest request, DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default);

    Task<PagedResult<WikiPageListing>> ListPublished(
        ListRequest request, CancellationToken cancellationToken = default);
}
