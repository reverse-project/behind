using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubGenreQueries(IFanSubContext context) : IFanSubGenreQueries
{
    public async Task<PagedResult<GenreListing>> ListGenres(
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var rows = InState(context.Genres, state);
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(genre => genre.Name.ToLower().Contains(value)));

        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(genre => genre.Name.ToLower())
                    .ThenBy(genre => EF.Property<Guid>(genre, VersionedColumns.Key))
                    .Select(genre => new GenreListing(
                        EF.Property<Guid>(genre, VersionedColumns.Key),
                        EF.Property<long>(genre, VersionedColumns.Version),
                        genre.Name,
                        state == DeletionState.Deleted)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(Genre),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }

        return page.ToPage(total, results);
    }

    public Task<PagedResult<GenreAssignmentListing>> ListIntellectualPropertyAssignments(
        Guid intellectualPropertyId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false) =>
        ListAssignments(
            context.IntellectualPropertyGenres,
            "IntellectualPropertyId",
            intellectualPropertyId,
            InState(context.IntellectualProperties, DeletionState.Active)
                .Select(property => EF.Property<Guid>(property, VersionedColumns.Key)),
            request,
            state,
            cancellationToken,
            includeLifecycleTokens);

    public async Task<PagedResult<GenreAssignmentListing>> ListWorkAssignments(
        Guid workId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        var page = request.Flipper;
        var work = await InState(context.Works, DeletionState.Active)
            .OfKey(workId)
            .Select(row => new
            {
                Id = EF.Property<Guid>(row, VersionedColumns.Key),
                IntellectualPropertyId = EF.Property<Guid>(row, "IntellectualPropertyId")
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (work is null
            || !await InState(context.IntellectualProperties, DeletionState.Active)
                .OfKey(work.IntellectualPropertyId)
                .AnyAsync(cancellationToken))
        {
            return page.ToPage<GenreAssignmentListing>(0, []);
        }

        var result = await ListAssignments(
            context.WorkGenres,
            "WorkId",
            workId,
            InState(context.Works, DeletionState.Active)
                .Select(row => EF.Property<Guid>(row, VersionedColumns.Key)),
            request,
            state,
            cancellationToken,
            includeLifecycleTokens);
        if (includeLifecycleTokens)
        {
            await transaction!.CommitAsync(cancellationToken);
        }
        return result;
    }

    public async Task<PagedResult<GenreListing>> ListEffectiveWorkGenres(
        Guid workId,
        ListRequest request,
        CancellationToken cancellationToken = default)
    {
        var page = request.Flipper;
        var work = await InState(context.Works, DeletionState.Active)
            .OfKey(workId)
            .Select(row => new
            {
                Id = EF.Property<Guid>(row, VersionedColumns.Key),
                IntellectualPropertyId = EF.Property<Guid>(row, "IntellectualPropertyId")
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (work is null
            || !await InState(context.IntellectualProperties, DeletionState.Active)
                .OfKey(work.IntellectualPropertyId)
                .AnyAsync(cancellationToken))
        {
            return page.ToPage<GenreListing>(0, []);
        }

        var directGenreIds = InState(context.WorkGenres, DeletionState.Active)
            .Where(row => EF.Property<Guid>(row, "WorkId") == workId)
            .Select(row => EF.Property<Guid>(row, "GenreId"));
        var inheritedGenreIds = InState(context.IntellectualPropertyGenres, DeletionState.Active)
            .Where(row => EF.Property<Guid>(row, "IntellectualPropertyId") == work.IntellectualPropertyId)
            .Select(row => EF.Property<Guid>(row, "GenreId"));
        var effectiveGenreIds = directGenreIds.Union(inheritedGenreIds);
        var genres = InState(context.Genres, DeletionState.Active)
            .Where(genre => effectiveGenreIds.Contains(EF.Property<Guid>(genre, VersionedColumns.Key)));
        genres = FilterGenres(genres, request);

        var total = await genres.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                genres.OrderBy(genre => genre.Name.ToLower())
                    .ThenBy(genre => EF.Property<Guid>(genre, VersionedColumns.Key))
                    .Select(genre => new GenreListing(
                        EF.Property<Guid>(genre, VersionedColumns.Key),
                        EF.Property<long>(genre, VersionedColumns.Version),
                        genre.Name,
                        false)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return page.ToPage(total, results);
    }

    private async Task<PagedResult<GenreAssignmentListing>> ListAssignments<TEntity>(
        IQueryable<TEntity> assignments,
        string ownerProperty,
        Guid ownerId,
        IQueryable<Guid> visibleOwnerIds,
        ListRequest request,
        DeletionState state,
        CancellationToken cancellationToken,
        bool includeLifecycleTokens)
        where TEntity : class
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        var page = request.Flipper;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var ownerExists = await visibleOwnerIds.AnyAsync(id => id == ownerId, cancellationToken);
        if (!ownerExists)
        {
            return page.ToPage<GenreAssignmentListing>(0, []);
        }

        var matching = InState(assignments, state)
            .Where(row => EF.Property<Guid>(row, ownerProperty) == ownerId)
            .Join(
                FilterGenres(InState(context.Genres, DeletionState.Active), request),
                assignment => EF.Property<Guid>(assignment, "GenreId"),
                genre => EF.Property<Guid>(genre, VersionedColumns.Key),
                (assignment, genre) => new { Assignment = assignment, Genre = genre });

        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching.OrderBy(row => row.Genre.Name.ToLower())
                    .ThenBy(row => EF.Property<Guid>(row.Genre, VersionedColumns.Key))
                    .ThenBy(row => EF.Property<Guid>(row.Assignment, VersionedColumns.Key)))
            .Select(row => new GenreAssignmentListing(
                EF.Property<Guid>(row.Assignment, VersionedColumns.Key),
                EF.Property<long>(row.Assignment, VersionedColumns.Version),
                ownerId,
                EF.Property<Guid>(row.Assignment, "GenreId"),
                row.Genre.Name,
                state == DeletionState.Deleted))
            .ToListAsync(cancellationToken);

        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                typeof(TEntity).Name,
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }

        return page.ToPage(total, results);
    }

    private static IQueryable<Genre> FilterGenres(IQueryable<Genre> genres, ListRequest request)
    {
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        genres = term.Match(
            () => genres,
            value => string.IsNullOrEmpty(value)
                ? genres
                : genres.Where(genre => genre.Name.ToLower().Contains(value)));
        return genres.InBucket(genre => genre.Name, request.Letter);
    }

    private IQueryable<TEntity> InState<TEntity>(IQueryable<TEntity> rows, DeletionState state)
        where TEntity : class =>
        context.InDeletionState(rows, state).LatestOf(rows);

    private static string LifecycleEntityKey(Guid id, long version) => $"{id}:{version}";
}
