using Behind.Common;

namespace Behind.Sport.Database;

public interface IListingQueries<TListing>
{
    Task<PagedResult<TListing>> List(SportListRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetLetters(SportListRequest request, CancellationToken cancellationToken = default);

    Task<Option<TListing>> Find(Guid id, CancellationToken cancellationToken = default);
}
