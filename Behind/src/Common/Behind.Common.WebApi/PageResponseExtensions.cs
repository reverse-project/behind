using Behind.Common;

namespace Behind.Common.WebApi;

public static class PageResponseExtensions
{
    extension<T>(PagedResult<T> result)
    {
        public PageResponse<TItem> ToPageResponse<TItem>(Func<T, TItem> map) =>
            new(
                result.Total,
                result.Page,
                result.PageCount,
                result.PageSize,
                result.Results.Match(
                    () => (IReadOnlyList<TItem>)[],
                    items => items.Select(map).ToList()));
    }
}
