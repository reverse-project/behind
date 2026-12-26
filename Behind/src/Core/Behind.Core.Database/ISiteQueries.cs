using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;

namespace Behind.Core.Database;

public partial interface ISiteQueries
{
    public sealed record SiteVersionInfo(
        long Version,
        string Title,
        string Slug,
        Option<DateTimeOffset> PublishedAt,
        DateTimeOffset CreatedAt,
        bool IsActive);

    Task<PagedResult<SiteListing>> List(
        ListRequest request,
        DeletionState state,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetLetters(
        Option<string> search,
        DeletionState state,
        CancellationToken cancellationToken = default);

    Task<Option<SiteHistory>> FindHistory(Guid siteId, CancellationToken cancellationToken = default);

    Task<Option<SiteVersion>> FindVersion(VersionedKey<Guid> id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SiteSectionInfo>> FindSections(
        VersionedKey<Guid> id,
        CancellationToken cancellationToken = default);

    Task<Option<SiteVersion>> FindActiveBySlug(string slug, CancellationToken cancellationToken = default);
}
