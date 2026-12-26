using Behind.Common.WebApi;
using Behind.Core.Domain;

namespace Behind.Core.WebApi.Endpoints;

public sealed record SiteListResponse(PageResponse<SiteListItem> Sites, IReadOnlyList<string> Letters);

public sealed record SiteVersionItem(
    long Version,
    string Title,
    string Slug,
    DateTimeOffset? PublishedAt,
    DateTimeOffset CreatedAt,
    bool IsActive,
    bool IsDraft);

public sealed record SiteConflictResponse(string Reason);

public sealed record SiteSettingsResponse(string? IndexSlug, long MaxImageBytes, int MaxSections);

public sealed record SiteImageLimitResponse(long MaxBytes);
