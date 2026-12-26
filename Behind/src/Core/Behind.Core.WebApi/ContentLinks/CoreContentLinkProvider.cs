using Behind.Common.Modules;
using Behind.Common.WebApi.ContentLinks;
using Behind.Core.Database;

namespace Behind.Core.WebApi.ContentLinks;

public sealed class CoreContentLinkProvider(
    IDownloadQueries downloads,
    INewsQueries news,
    INewsCategoryQueries categories,
    TimeProvider timeProvider) : IContentLinkProvider
{
    public const string DownloadKind = "download";
    public const string NewsKind = "news";
    public const string NewsCategoryKind = "news-category";

    public string ModuleKey => "core";

    public IReadOnlyCollection<string> ResourceKinds => [DownloadKind, NewsKind, NewsCategoryKind];

    public sealed class Contribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(CoreContentLinkProvider);
    }

    public async Task<IReadOnlyList<ContentLinkTargetInfo>> Resolve(
        IReadOnlyCollection<ContentLinkTarget> targets,
        CancellationToken cancellationToken)
    {
        var downloadIds = targets
            .Where(target => target.ModuleKey == ModuleKey
                && target.ResourceKind == DownloadKind
                && target.Version is null)
            .Select(target => target.ResourceId)
            .Distinct()
            .ToArray();
        var newsIds = targets
            .Where(target => target.ModuleKey == ModuleKey
                && target.ResourceKind == NewsKind
                && target.Version is null)
            .Select(target => target.ResourceId)
            .Distinct()
            .ToArray();
        var newsCategoryIds = targets
            .Where(target => target.ModuleKey == ModuleKey
                && target.ResourceKind == NewsCategoryKind
                && target.Version is null)
            .Select(target => target.ResourceId)
            .Distinct()
            .ToArray();

        var downloadInfos = await downloads.ResolvePublic(downloadIds, cancellationToken);
        var newsInfos = await news.ResolvePublic(newsIds, timeProvider.GetUtcNow(), cancellationToken);
        var newsCategoryInfos = newsCategoryIds.Length == 0
            ? []
            : (await categories.ListActive(cancellationToken))
                .Where(category => newsCategoryIds.Contains(category.Id.Key))
                .Select(category => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, NewsCategoryKind, category.Id.Key),
                    category.Name,
                    $"#/news?category={category.Id.Key}"))
                .ToArray();

        return downloadInfos.Select(download => new ContentLinkTargetInfo(
                new ContentLinkTarget(ModuleKey, DownloadKind, download.Id),
                download.DisplayName,
                $"/downloads/files/{download.Id}"))
            .Concat(newsInfos.Select(item => new ContentLinkTargetInfo(
                new ContentLinkTarget(ModuleKey, NewsKind, item.Id.Key),
                item.Title,
                $"#/news/{item.Id.Key}")))
            .Concat(newsCategoryInfos)
            .ToArray();
    }

    public async Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
        string resourceKind,
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        if (resourceKind == DownloadKind)
        {
            return (await downloads.SearchPublic(query, limit, cancellationToken))
                .Select(download => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, DownloadKind, download.Id),
                    download.DisplayName,
                    $"/downloads/files/{download.Id}"))
                .ToArray();
        }

        if (resourceKind == NewsKind)
        {
            return (await news.SearchPublic(query, limit, timeProvider.GetUtcNow(), cancellationToken))
                .Select(item => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, NewsKind, item.Id.Key),
                    item.Title,
                    $"#/news/{item.Id.Key}"))
                .ToArray();
        }

        if (resourceKind == NewsCategoryKind)
        {
            return (await categories.ListActive(cancellationToken))
                .Where(category => category.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
                .Take(limit)
                .Select(category => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, NewsCategoryKind, category.Id.Key),
                    category.Name,
                    $"#/news?category={category.Id.Key}"))
                .ToArray();
        }

        return [];
    }
}
