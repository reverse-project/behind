using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubGenreQueries
{
    Task<PagedResult<GenreListing>> ListGenres(
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<GenreAssignmentListing>> ListIntellectualPropertyAssignments(
        Guid intellectualPropertyId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<GenreAssignmentListing>> ListWorkAssignments(
        Guid workId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<GenreListing>> ListEffectiveWorkGenres(
        Guid workId,
        ListRequest request,
        CancellationToken cancellationToken = default);
}
