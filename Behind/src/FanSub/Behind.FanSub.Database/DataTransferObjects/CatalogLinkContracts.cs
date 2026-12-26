using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record CatalogLinkDraft(CatalogLinkKind Kind, string Label, string Url);

public sealed record CatalogLinkListing(
    Guid Id,
    long Version,
    CatalogLinkOwnerScope OwnerScope,
    Guid OwnerId,
    CatalogLinkKind Kind,
    string Label,
    string Url,
    bool IsDeleted,
    long LifecycleToken = 0);
