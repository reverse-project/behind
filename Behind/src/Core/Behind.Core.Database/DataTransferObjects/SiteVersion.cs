using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record SiteVersion(
    VersionedKey<Guid> Id,
    string Title,
    string Slug,
    string Content,
    Option<DateTimeOffset> PublishedAt,
    DateTimeOffset CreatedAt,
    bool HideTitle)
{
    public bool IsDraft => PublishedAt.Match(() => true, _ => false);
}
