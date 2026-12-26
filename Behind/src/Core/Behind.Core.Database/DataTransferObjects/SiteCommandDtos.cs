using Behind.Common;
using Behind.Core.Domain;

namespace Behind.Core.Database;

public partial interface ISiteCommands
{
    public sealed record SiteSectionDraft(
        SiteSectionTheme Theme,
        string Title,
        string Content,
        Option<Guid> ImageId,
        string ImageAlt,
        SiteSectionImagePosition ImagePosition,
        Option<Guid> Id = default);
}

public abstract record SiteSaveResult
{
    public sealed record Saved(VersionedKey<Guid> Id) : SiteSaveResult;

    public sealed record NotFound : SiteSaveResult;

    public sealed record SlugTaken : SiteSaveResult;

    public sealed record UnknownImage : SiteSaveResult;

    public sealed record VersionConflict : SiteSaveResult;
}
