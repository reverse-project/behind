using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Behind.Core.WebApi;

public sealed class ModuleSiteVersions(
    AbstractCoreContext context,
    ISiteQueries sites,
    IUserSettingQueries userSettings,
    IConfiguration configuration,
    TimeProvider clock) : IModuleSiteVersions
{
    public async Task<Option<IModuleSiteVersions.SiteVersion>> FindUnlocalized(
        Guid userId, VersionedKey<Guid> id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var scope = await NotificationUserScope.Create(
            context, userId, userSettings, configuration, clock, cancellationToken);
        if (context.HiddenContentIds.Contains(id.Key))
        {
            return FunctionalExtensions.None;
        }
        context.IncludeAllContentLocales = true;
        var assignments = await context.ContentLocales.LatestOf(context.ContentLocales)
            .Select(item => new ContentLocaleItem(
                item.EntityType, EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty), item.Locale))
            .ToListAsync(cancellationToken);
        context.HiddenLocaleContentKeys = await context.HiddenForContentLocale(assignments, null, cancellationToken);
        context.IncludeAllContentLocales = false;
        return (await sites.FindVersion(id, cancellationToken))
            .Map(site => new IModuleSiteVersions.SiteVersion(site.Id, site.Title, site.Slug, site.Content));
    }
}
