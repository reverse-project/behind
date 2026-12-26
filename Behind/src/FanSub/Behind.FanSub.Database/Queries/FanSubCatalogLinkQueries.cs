using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubCatalogLinkQueries(IFanSubContext context) : IFanSubCatalogLinkQueries
{
    public Task<bool> IsVisibleOwner(CatalogLinkOwnerScope ownerScope, Guid ownerId, CancellationToken cancellationToken = default) =>
        context.IsVisibleCatalogLinkOwner(ownerScope, ownerId, cancellationToken);

    public async Task<Option<CatalogLinkListing>> Find(Guid id, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var row = await ActiveLatest(context.CatalogLinks)
            .OfKey(id)
            .Select(link => new Row
            {
                Id = EF.Property<Guid>(link, VersionedColumns.Key),
                Version = EF.Property<long>(link, VersionedColumns.Version),
                OwnerScope = EF.Property<int>(link, "OwnerScope"),
                OwnerId = EF.Property<Guid>(link, "OwnerId"),
                Kind = link.Kind,
                Label = link.Label,
                Url = link.Url
            })
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null || !TryOwnerScope(row.OwnerScope, out var ownerScope)
            || !await context.IsVisibleCatalogLinkOwner(ownerScope, row.OwnerId, cancellationToken))
        {
            return None;
        }
        var lifecycleToken = await context.LifecycleTokenAsync(
            nameof(CatalogLink), LifecycleEntityKey(row.Id, row.Version), cancellationToken);
        var result = Some(ToListing(row, ownerScope, lifecycleToken: lifecycleToken));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<PagedResult<CatalogLinkListing>> List(
        CatalogLinkOwnerScope ownerScope,
        Guid ownerId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        CatalogLinkKind? kind = null)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var page = request.Flipper;
        if (!Enum.IsDefined(ownerScope) || ownerId == Guid.Empty
            || !await context.IsVisibleCatalogLinkOwner(ownerScope, ownerId, cancellationToken))
        {
            return page.ToPage<CatalogLinkListing>(0, []);
        }

        using var deletedScope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var rows = context.InDeletionState(context.CatalogLinks, state)
            .LatestOf(context.CatalogLinks)
            .Where(link => EF.Property<int>(link, "OwnerScope") == (int)ownerScope
                           && EF.Property<Guid>(link, "OwnerId") == ownerId);
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(link => link.Label.ToLower().Contains(value) || link.Url.ToLower().Contains(value)));
        if (kind.HasValue)
        {
            rows = rows.Where(link => link.Kind == kind.Value);
        }

        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(link => link.Label.ToLower())
                    .ThenBy(link => EF.Property<Guid>(link, VersionedColumns.Key))
                    .Select(link => new Row
                    {
                        Id = EF.Property<Guid>(link, VersionedColumns.Key),
                        Version = EF.Property<long>(link, VersionedColumns.Version),
                        OwnerScope = EF.Property<int>(link, "OwnerScope"),
                        OwnerId = EF.Property<Guid>(link, "OwnerId"),
                        Kind = link.Kind,
                        Label = link.Label,
                        Url = link.Url
                    }))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var lifecycleTokens = await context.LifecycleTokensAsync(
            nameof(CatalogLink),
            results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
            cancellationToken);
        var result = page.ToPage(total, results
            .Select(row => ToListing(
                row, ownerScope, state == DeletionState.Deleted,
                lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]))
            .ToList());
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private IQueryable<TEntity> ActiveLatest<TEntity>(IQueryable<TEntity> rows) where TEntity : class =>
        context.InDeletionState(rows, DeletionState.Active).LatestOf(rows);

    private static bool TryOwnerScope(int value, out CatalogLinkOwnerScope ownerScope)
    {
        ownerScope = (CatalogLinkOwnerScope)value;
        return Enum.IsDefined(ownerScope);
    }

    private static CatalogLinkListing ToListing(
        Row row,
        CatalogLinkOwnerScope ownerScope,
        bool isDeleted = false,
        long lifecycleToken = 0) =>
        new(row.Id, row.Version, ownerScope, row.OwnerId, row.Kind, row.Label, row.Url, isDeleted, lifecycleToken);

    private static string LifecycleEntityKey(Guid id, long version) => $"{id}:{version}";

    private sealed class Row
    {
        public Guid Id { get; init; }
        public long Version { get; init; }
        public int OwnerScope { get; init; }
        public Guid OwnerId { get; init; }
        public CatalogLinkKind Kind { get; init; }
        public string Label { get; init; } = string.Empty;
        public string Url { get; init; } = string.Empty;
    }
}
