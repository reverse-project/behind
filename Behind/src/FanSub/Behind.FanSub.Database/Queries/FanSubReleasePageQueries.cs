using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubReleasePageQueries(IFanSubContext context)
    : IFanSubReleasePageQueries
{
    public async Task<Option<IReadOnlyList<ReleasePageListing>>> ListDraft(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default,
        DeletionState state = DeletionState.Active)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        if (!await IsVisibleDraft(releaseId, releaseVersion, cancellationToken))
        {
            return None;
        }

        using var includeDeleted = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var source = context.ReleasePages;
        var pages = await context.InDeletionState(source, state)
            .LatestOf(source)
            .Where(page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                           && EF.Property<long>(page, "ReleaseVersion") == releaseVersion)
            .OrderBy(page => page.Position)
            .ThenBy(page => EF.Property<Guid>(page, VersionedColumns.Key))
            .Select(page => new ReleasePageListing(
                EF.Property<Guid>(page, VersionedColumns.Key),
                EF.Property<long>(page, VersionedColumns.Version),
                EF.Property<Guid>(page, "ReleaseId"),
                EF.Property<long>(page, "ReleaseVersion"),
                page.ImageId,
                page.FileName,
                page.Position))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var lifecycleTokens = await context.LifecycleTokensAsync(
            nameof(ReleasePage),
            pages.Select(page => LifecycleEntityKey(page.Id, page.Version)).ToArray(),
            cancellationToken);
        var result = Some<IReadOnlyList<ReleasePageListing>>(pages
            .Select(page => page with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(page.Id, page.Version)]
            })
            .ToArray());
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<Option<ReleasePageListing>> FindDraftPage(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        CancellationToken cancellationToken = default)
    {
        if (!await IsVisibleDraft(releaseId, releaseVersion, cancellationToken))
        {
            return None;
        }

        var source = context.ReleasePages;
        var page = await context.InDeletionState(source, DeletionState.Active)
            .LatestOf(source)
            .Where(row => EF.Property<Guid>(row, VersionedColumns.Key) == pageId
                          && EF.Property<Guid>(row, "ReleaseId") == releaseId
                          && EF.Property<long>(row, "ReleaseVersion") == releaseVersion)
            .Select(row => new ReleasePageListing(
                EF.Property<Guid>(row, VersionedColumns.Key),
                EF.Property<long>(row, VersionedColumns.Version),
                EF.Property<Guid>(row, "ReleaseId"),
                EF.Property<long>(row, "ReleaseVersion"),
                row.ImageId,
                row.FileName,
                row.Position))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        return page is null ? None : Some(page);
    }

    public async Task<Option<Option<string>>> FindDraftContentLocale(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default)
    {
        var source = context.Releases;
        var visible = await context.InDeletionState(source, DeletionState.Active)
            .LatestOf(source)
            .Where(row => EF.Property<Guid>(row, VersionedColumns.Key) == releaseId
                          && EF.Property<long>(row, VersionedColumns.Version) == releaseVersion
                          && row.Status == ReleaseStatus.Draft)
            .AnyAsync(cancellationToken);
        if (!visible || context.Context is not IContentLocaleStore locales)
        {
            return None;
        }

        return await locales.FindEffectiveContentLocale(nameof(Release), releaseId, cancellationToken);
    }

    public async Task<Option<PublishedReleasePageSet>> FindPublishedRelease(
        Guid releaseId,
        CancellationToken cancellationToken = default)
    {
        var units = ActiveLatest(context.WorkUnits);
        var works = ActiveLatest(context.Works);
        var properties = ActiveLatest(context.IntellectualProperties);
        var pages = ActiveLatest(context.ReleasePages);

        var rows = await PublishedLatest()
            .OfKey(releaseId)
            .Join(
                units,
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (release, unit) => new { Release = release, Unit = unit })
            .Join(
                works,
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Release, row.Unit, Work = work })
            .Join(
                properties,
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new { row.Release, row.Unit, row.Work, Property = property })
            .Join(
                pages,
                row => new
                {
                    ReleaseId = EF.Property<Guid>(row.Release, VersionedColumns.Key),
                    ReleaseVersion = EF.Property<long>(row.Release, VersionedColumns.Version)
                },
                page => new
                {
                    ReleaseId = EF.Property<Guid>(page, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(page, "ReleaseVersion")
                },
                (row, page) => new
                {
                    row.Release,
                    row.Unit,
                    row.Work,
                    row.Property,
                    Page = page
                })
            .OrderBy(row => row.Page.Position)
            .ThenBy(row => EF.Property<Guid>(row.Page, VersionedColumns.Key))
            .Select(row => new
            {
                Release = new ReleaseListing(
                    EF.Property<Guid>(row.Release, VersionedColumns.Key),
                    EF.Property<long>(row.Release, VersionedColumns.Version),
                    EF.Property<Guid>(row.Release, "WorkUnitId"),
                    row.Unit.Name,
                    EF.Property<Guid>(row.Unit, "WorkId"),
                    row.Work.Name,
                    EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                    row.Property.Name,
                    row.Release.Locale,
                    row.Release.Status,
                    row.Release.Description,
                    false,
                    row.Work.Kind),
                Page = new ReleasePageListing(
                    EF.Property<Guid>(row.Page, VersionedColumns.Key),
                    EF.Property<long>(row.Page, VersionedColumns.Version),
                    EF.Property<Guid>(row.Page, "ReleaseId"),
                    EF.Property<long>(row.Page, "ReleaseVersion"),
                    row.Page.ImageId,
                    row.Page.FileName,
                    row.Page.Position)
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return None;
        }

        return Some(new PublishedReleasePageSet(rows[0].Release, rows.Select(row => row.Page).ToArray()));
    }

    public async Task<Option<ReleasePageListing>> FindPublishedPage(
        Guid pageId,
        CancellationToken cancellationToken = default)
    {
        var units = ActiveLatest(context.WorkUnits);
        var works = ActiveLatest(context.Works);
        var properties = ActiveLatest(context.IntellectualProperties);

        var page = await ActiveLatest(context.ReleasePages)
            .OfKey(pageId)
            .Join(
                PublishedLatest(),
                row => EF.Property<Guid>(row, "ReleaseId"),
                release => EF.Property<Guid>(release, VersionedColumns.Key),
                (row, release) => new { Page = row, Release = release })
            .Where(row => EF.Property<long>(row.Page, "ReleaseVersion")
                          == EF.Property<long>(row.Release, VersionedColumns.Version))
            .Join(
                units,
                row => EF.Property<Guid>(row.Release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (row, unit) => new { row.Page, row.Release, Unit = unit })
            .Join(
                works,
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Page, row.Release, Work = work })
            .Join(
                properties,
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, _) => row.Page)
            .Select(row => new ReleasePageListing(
                EF.Property<Guid>(row, VersionedColumns.Key),
                EF.Property<long>(row, VersionedColumns.Version),
                EF.Property<Guid>(row, "ReleaseId"),
                EF.Property<long>(row, "ReleaseVersion"),
                row.ImageId,
                row.FileName,
                row.Position))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        return page is null ? None : Some(page);
    }

    private Task<bool> IsVisibleDraft(Guid releaseId, long releaseVersion, CancellationToken cancellationToken)
    {
        var source = context.Releases;
        return context.InDeletionState(source, DeletionState.Active)
            .LatestOf(source)
            .AnyAsync(
                release => EF.Property<Guid>(release, VersionedColumns.Key) == releaseId
                           && EF.Property<long>(release, VersionedColumns.Version) == releaseVersion
                           && release.Status == ReleaseStatus.Draft,
                cancellationToken);
    }

    private IQueryable<Release> PublishedLatest()
    {
        var published = context.Releases.Where(release => release.Status == ReleaseStatus.Published);
        return context.InDeletionState(published, DeletionState.Active).LatestOf(published);
    }

    private IQueryable<TEntity> ActiveLatest<TEntity>(IQueryable<TEntity> rows)
        where TEntity : class =>
        context.InDeletionState(rows, DeletionState.Active).LatestOf(rows);

    private static string LifecycleEntityKey(Guid id, long version) => $"{id}:{version}";
}
