using Behind.Common.WebApi.ContentLinks;
using Behind.Common.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Queries;

namespace Behind.FanSub.WebApi.ContentLinks;

public sealed class FanSubContentLinkProvider(IFanSubCatalogQueries catalog) : IContentLinkProvider
{
    public const string IntellectualPropertyKind = "ip";
    public const string ReleaseKind = "release";

    public string ModuleKey => FanSubModuleNames.Key;

    public IReadOnlyCollection<string> ResourceKinds => [IntellectualPropertyKind, ReleaseKind];

    public sealed class Contribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(FanSubContentLinkProvider);
    }

    public async Task<IReadOnlyList<ContentLinkTargetInfo>> Resolve(
        IReadOnlyCollection<ContentLinkTarget> targets,
        CancellationToken cancellationToken)
    {
        var ids = targets
            .Where(target => target.ModuleKey == ModuleKey
                && target.ResourceKind == IntellectualPropertyKind
                && target.Version is null)
            .Select(target => target.ResourceId)
            .Distinct()
            .ToArray();
        var properties = await catalog.ResolvePublicIntellectualProperties(ids, cancellationToken);
        var releaseTargets = targets
            .Where(target => target.ModuleKey == ModuleKey
                && target.ResourceKind == ReleaseKind
                && target.Version is > 0)
            .ToArray();
        var releases = await catalog.ResolvePublicReleases(
            releaseTargets.Select(target => target.ResourceId).Distinct().ToArray(),
            cancellationToken);

        return properties.Select(property => new ContentLinkTargetInfo(
            new ContentLinkTarget(ModuleKey, IntellectualPropertyKind, property.Id),
            property.Name,
            $"#/fansub/catalog/{property.Id}"))
            .Concat(releases
                .Where(release => releaseTargets.Contains(
                    new ContentLinkTarget(ModuleKey, ReleaseKind, release.Id, release.Version)))
                .Select(release => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, ReleaseKind, release.Id, release.Version),
                    $"{release.IntellectualPropertyName} - {release.WorkName} - {release.WorkUnitName} ({release.Locale})",
                    $"#/fansub/reader/{release.Id}")))
            .ToArray();
    }

    public async Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
        string resourceKind,
        string query,
        int limit,
        CancellationToken cancellationToken)
    {
        if (resourceKind == IntellectualPropertyKind)
        {
            var properties = await catalog.SearchPublicIntellectualProperties(query, limit, cancellationToken);
            return properties.Select(property => new ContentLinkTargetInfo(
                new ContentLinkTarget(ModuleKey, IntellectualPropertyKind, property.Id),
                property.Name,
                $"#/fansub/catalog/{property.Id}")).ToArray();
        }

        if (resourceKind == ReleaseKind)
        {
            var releases = await catalog.SearchPublicReleases(query, limit, cancellationToken);
            return releases.Select(release => new ContentLinkTargetInfo(
                new ContentLinkTarget(ModuleKey, ReleaseKind, release.Id, release.Version),
                $"{release.IntellectualPropertyName} - {release.WorkName} - {release.WorkUnitName} ({release.Locale})",
                $"#/fansub/reader/{release.Id}")).ToArray();
        }

        return [];
    }
}
