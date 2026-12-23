using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubWikiQueries(IFanSubContext context) : IFanSubWikiQueries
{
    public async Task<Option<WikiPageListing>> Find(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var row = await Project(VisibleReferences(ActiveLatest(context.WikiPages)).OfKey(id))
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return None;
        }

        var lifecycleToken = await context.LifecycleTokenAsync(
            nameof(WikiPage), LifecycleEntityKey(row.Id, row.Version), cancellationToken);
        var result = Some(ToListing(row, lifecycleToken: lifecycleToken));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<Option<WikiPageListing>> FindPublished(Guid id, CancellationToken cancellationToken = default)
    {
        var row = await Project(Published().OfKey(id)).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(ToListing(row));
    }

    public async Task<PagedResult<WikiPageListing>> List(
        ListRequest request, DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var pages = VisibleReferences(context.InDeletionState(context.WikiPages, state)
            .LatestOf(context.WikiPages));
        return await Page(pages, request, state == DeletionState.Deleted, true, cancellationToken);
    }

    public async Task<PagedResult<WikiPageListing>> ListPublished(
        ListRequest request, CancellationToken cancellationToken = default) =>
        await Page(Published(), request, false, false, cancellationToken);

    private async Task<PagedResult<WikiPageListing>> Page(
        IQueryable<WikiPage> pages,
        ListRequest request,
        bool deleted,
        bool includeLifecycleTokens,
        CancellationToken cancellationToken)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        pages = request.Search.Match(
            () => pages,
            term => string.IsNullOrWhiteSpace(term)
                ? pages
                : pages.Where(page => page.Title.ToLower().Contains(term.Trim().ToLower())));
        var total = await pages.LongCountAsync(cancellationToken);
        var rows = await Project(request.Flipper.Apply(
                pages.OrderBy(page => page.Title)
                    .ThenBy(page => EF.Property<Guid>(page, VersionedColumns.Key))))
            .AsNoTracking().ToListAsync(cancellationToken);
        var lifecycleTokens = includeLifecycleTokens
            ? await context.LifecycleTokensAsync(
                nameof(WikiPage),
                rows.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken)
            : new Dictionary<string, long>();
        var result = request.Flipper.ToPage(total, rows
            .Select(row => ToListing(
                row, deleted,
                includeLifecycleTokens ? lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)] : 0))
            .ToList());
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private IQueryable<WikiPage> Published()
    {
        var published = context.WikiPages.Where(page => page.Status == WikiPageStatus.Published);
        var latestPublished = context.InDeletionState(published, DeletionState.Active).LatestOf(published);
        var active = ActiveLatest(context.WikiPages)
            .Select(page => EF.Property<Guid>(page, VersionedColumns.Key));
        var publicReleases = new FanSubCatalogQueries(context).PublicReleaseRows();
        return latestPublished.Where(page =>
            active.Contains(EF.Property<Guid>(page, VersionedColumns.Key))
            && (!EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId").HasValue
                || publicReleases.Any(release => release.IntellectualPropertyId
                    == EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId")))
            && (!EF.Property<Guid?>(page, "ReferencedWorkId").HasValue
                || publicReleases.Any(release => release.WorkId == EF.Property<Guid?>(page, "ReferencedWorkId"))));
    }

    private IQueryable<WikiPage> VisibleReferences(IQueryable<WikiPage> pages)
    {
        var properties = ActiveLatest(context.IntellectualProperties);
        var works = ActiveLatest(context.Works).Join(properties,
            work => EF.Property<Guid>(work, "IntellectualPropertyId"),
            property => EF.Property<Guid>(property, VersionedColumns.Key),
            (work, _) => work);
        return pages.Where(page =>
            (!EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId").HasValue
             || properties.Any(property => EF.Property<Guid>(property, VersionedColumns.Key)
                 == EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId")))
            && (!EF.Property<Guid?>(page, "ReferencedWorkId").HasValue
                || works.Any(work => EF.Property<Guid>(work, VersionedColumns.Key)
                    == EF.Property<Guid?>(page, "ReferencedWorkId"))));
    }

    private IQueryable<T> ActiveLatest<T>(IQueryable<T> rows) where T : class =>
        context.InDeletionState(rows, DeletionState.Active).LatestOf(rows);

    private static IQueryable<Row> Project(IQueryable<WikiPage> rows) =>
        rows.Select(page => new Row
        {
            Id = EF.Property<Guid>(page, VersionedColumns.Key),
            Version = EF.Property<long>(page, VersionedColumns.Version),
            Title = page.Title,
            Body = page.Body,
            Status = page.Status,
            PropertyId = EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId"),
            WorkId = EF.Property<Guid?>(page, "ReferencedWorkId"),
            Url = EF.Property<string?>(page, "CoreArticleUrl")
        });

    private static WikiPageListing ToListing(Row row, bool deleted = false, long lifecycleToken = 0) =>
        new(row.Id, row.Version, row.Title, row.Body, row.Status,
            row.PropertyId.ToOption(), row.WorkId.ToOption(), row.Url.ToOption(), deleted, lifecycleToken);

    private static string LifecycleEntityKey(Guid id, long version) => $"{id}:{version}";

    private sealed class Row
    {
        public Guid Id { get; init; }
        public long Version { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Body { get; init; } = string.Empty;
        public WikiPageStatus Status { get; init; }
        public Guid? PropertyId { get; init; }
        public Guid? WorkId { get; init; }
        public string? Url { get; init; }
    }
}
