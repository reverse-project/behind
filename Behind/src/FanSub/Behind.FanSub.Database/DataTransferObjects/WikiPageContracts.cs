using Behind.Common;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record WikiPageDraft(
    string Title,
    string Body,
    Option<Guid> IntellectualPropertyId,
    Option<Guid> WorkId,
    Option<string> CoreArticleUrl);

public sealed record WikiPageListing(
    Guid Id,
    long Version,
    string Title,
    string Body,
    WikiPageStatus Status,
    Option<Guid> IntellectualPropertyId,
    Option<Guid> WorkId,
    Option<string> CoreArticleUrl,
    bool IsDeleted,
    long LifecycleToken = 0);
