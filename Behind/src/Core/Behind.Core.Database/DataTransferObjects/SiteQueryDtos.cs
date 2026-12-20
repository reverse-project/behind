using Behind.Common;
using Behind.Core.Domain;

namespace Behind.Core.Database;

public partial interface ISiteQueries
{
    public sealed record SiteListing(
        Guid Id,
        string Title,
        string Slug,
        long LatestVersion,
        Option<long> ActiveVersion,
        Option<string> ActiveSlug,
        DateTimeOffset UpdatedAt);

    public sealed record SiteSectionInfo(
        Guid Id,
        SiteSectionTheme Theme,
        string Title,
        string Content,
        Option<Guid> ImageId,
        string ImageAlt,
        SiteSectionImagePosition ImagePosition,
        int Position);

    public sealed record SiteHistory(Guid Id, Option<long> ActiveVersion, IReadOnlyList<SiteVersionInfo> Versions);
}
