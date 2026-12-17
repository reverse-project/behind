using Behind.Common;

namespace Behind.Common.WebApi;

public sealed record PageResponse<T>(long Total, long Page, long PageCount, int PageSize, IReadOnlyList<T> Items);
