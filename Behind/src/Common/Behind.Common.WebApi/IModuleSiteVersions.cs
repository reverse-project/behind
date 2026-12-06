using Behind.Common;

namespace Behind.Common.WebApi;

public interface IModuleSiteVersions
{
    public sealed record SiteVersion(VersionedKey<Guid> Id, string Title, string Slug, string Content);

    Task<Option<SiteVersion>> FindUnlocalized(
        Guid userId, VersionedKey<Guid> id, CancellationToken cancellationToken);
}
