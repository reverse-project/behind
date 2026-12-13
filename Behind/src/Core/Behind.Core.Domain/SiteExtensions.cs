using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public static class SiteExtensions
{
    extension(Site site)
    {
        public Site WithId(VersionedKey<Guid> id) => site with { Id = id };

        public Site WithPublishedAt(Option<DateTimeOffset> publishedAt) => site with { PublishedAt = publishedAt };

        public bool IsDraft => site.PublishedAt.Match(() => true, _ => false);
    }
}
