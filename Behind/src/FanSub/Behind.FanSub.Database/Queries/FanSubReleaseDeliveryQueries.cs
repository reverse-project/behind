using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubReleaseDeliveryQueries(
    IFanSubContext context,
    IFanSubCatalogQueries catalog,
    IFanSubReleaseSubmissionQueries submissions) : IFanSubReleaseDeliveryQueries
{
    public async Task<Option<IReadOnlyList<ReleaseDeliveryListing>>> ListDraft(
        Guid releaseId, long releaseVersion, CancellationToken cancellationToken = default,
        DeletionState state = DeletionState.Active)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var release = (await catalog.FindRelease(releaseId, cancellationToken)).ToNullable();
        if (release is null || release.Status != ReleaseStatus.Draft || release.Version != releaseVersion)
        {
            return None;
        }
        using var includeDeleted = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var result = Some<IReadOnlyList<ReleaseDeliveryListing>>(
            await Items(releaseId, releaseVersion, state, includeLifecycleTokens: true, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<Option<IReadOnlyList<ReleaseDeliveryListing>>> ListPublished(
        Guid releaseId, CancellationToken cancellationToken = default)
    {
        var release = await new FanSubCatalogQueries(context).PublicReleaseRows()
            .Where(row => row.Id == releaseId)
            .Select(row => new { row.Version })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return None;
        }
        return Some<IReadOnlyList<ReleaseDeliveryListing>>(
            await Items(
                releaseId, release.Version, DeletionState.Active, includeLifecycleTokens: false, cancellationToken));
    }

    public async Task<Option<IReadOnlyList<ReleaseDeliveryListing>>> ListSubmission(
        Guid submissionId, CancellationToken cancellationToken = default)
    {
        var submission = (await submissions.Find(submissionId, cancellationToken)).ToNullable();
        if (submission is null || !await HasVisibleReleaseVersion(
                submission.ReleaseId, submission.ReleaseVersion, cancellationToken))
        {
            return None;
        }
        return Some<IReadOnlyList<ReleaseDeliveryListing>>(
            await Items(
                submission.ReleaseId,
                submission.ReleaseVersion,
                DeletionState.Active,
                includeLifecycleTokens: false,
                cancellationToken));
    }

    private async Task<IReadOnlyList<ReleaseDeliveryListing>> Items(
        Guid releaseId,
        long releaseVersion,
        DeletionState state,
        bool includeLifecycleTokens,
        CancellationToken cancellationToken)
    {
        var source = context.ReleaseDeliveryItems;
        var rows = await context.InDeletionState(source, state).LatestOf(source)
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == releaseVersion)
            .OrderBy(item => item.Name)
            .ThenBy(item => EF.Property<Guid>(item, VersionedColumns.Key))
            .Select(item => new ReleaseDeliveryListing(
                EF.Property<Guid>(item, VersionedColumns.Key),
                EF.Property<long>(item, VersionedColumns.Version),
                EF.Property<Guid>(item, "ReleaseId"),
                EF.Property<long>(item, "ReleaseVersion"),
                item.Kind, item.Name, item.FileId, item.Address))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (!includeLifecycleTokens)
        {
            return rows;
        }

        var lifecycleTokens = await context.LifecycleTokensAsync(
            nameof(ReleaseDeliveryItem),
            rows.Select(item => LifecycleEntityKey(item.Id, item.Version)).ToArray(),
            cancellationToken);
        return rows.Select(item => item with
        {
            LifecycleToken = lifecycleTokens[LifecycleEntityKey(item.Id, item.Version)]
        }).ToArray();
    }

    private Task<bool> HasVisibleReleaseVersion(
        Guid releaseId, long releaseVersion, CancellationToken cancellationToken)
    {
        var releases = context.InDeletionState(context.Releases, DeletionState.Active);
        return releases
            .Where(release => EF.Property<Guid>(release, VersionedColumns.Key) == releaseId
                              && EF.Property<long>(release, VersionedColumns.Version) == releaseVersion)
            .Join(ActiveLatest(context.WorkUnits),
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (_, unit) => unit)
            .Join(ActiveLatest(context.Works),
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (_, work) => work)
            .Join(ActiveLatest(context.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, _) => work)
            .AnyAsync(cancellationToken);
    }

    private IQueryable<T> ActiveLatest<T>(IQueryable<T> rows) where T : class =>
        context.InDeletionState(rows, DeletionState.Active).LatestOf(rows);

    private static string LifecycleEntityKey(Guid id, long version) => $"{id}:{version}";
}
