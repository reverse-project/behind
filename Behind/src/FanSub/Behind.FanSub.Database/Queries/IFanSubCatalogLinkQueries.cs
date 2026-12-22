using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubCatalogLinkQueries
{
    Task<bool> IsVisibleOwner(CatalogLinkOwnerScope ownerScope, Guid ownerId, CancellationToken cancellationToken = default);
    Task<Option<CatalogLinkListing>> Find(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<CatalogLinkListing>> List(
        CatalogLinkOwnerScope ownerScope,
        Guid ownerId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        CatalogLinkKind? kind = null);
}
