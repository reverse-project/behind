using Behind.Common;
using Behind.Common.Database;

namespace Behind.Core.Database;

public interface INewsCategoryQueries
{
    public sealed record NewsCategoryListing(
        VersionedKey<Guid> Id,
        string Name,
        Option<Guid> HeaderImageId);

    Task<PagedResult<NewsCategoryListing>> List(
        ListRequest request,
        DeletionState state,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetLetters(
        Option<string> search,
        DeletionState state,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NewsCategoryListing>> ListActive(CancellationToken cancellationToken = default);

    Task<bool> IsActive(Guid id, CancellationToken cancellationToken = default);
}
