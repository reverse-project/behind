using Behind.Common;
using Behind.Common.Database;

namespace Behind.Quotes.Database;

public interface IQuoteQueries
{
    Task<PagedResult<QuoteListing>> List(
        ListRequest request,
        DeletionState state,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetLetters(
        ListRequest request,
        DeletionState state,
        CancellationToken cancellationToken = default);
}
