using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubWorkContributorQueries(IFanSubContext context) : IFanSubWorkContributorQueries
{
    public async Task<Option<PublicWorkContributors>> Find(
        Guid propertyId, Guid workId, CancellationToken cancellationToken = default)
    {
        var properties = ActiveLatest(context.IntellectualProperties);
        var works = ActiveLatest(context.Works);
        var visible = await works.Where(work =>
                EF.Property<Guid>(work, VersionedColumns.Key) == workId
                && EF.Property<Guid>(work, "IntellectualPropertyId") == propertyId)
            .AnyAsync(work => properties.Any(property =>
                EF.Property<Guid>(property, VersionedColumns.Key) == propertyId), cancellationToken);
        if (!visible)
        {
            return None;
        }

        var activeReleaseIds = ActiveLatest(context.Releases)
            .Select(release => EF.Property<Guid>(release, VersionedColumns.Key));
        var catalog = new FanSubCatalogQueries(context);
        var releases = catalog.PublicReleaseRows()
            .Where(release => release.IntellectualPropertyId == propertyId && release.WorkId == workId
                              && activeReleaseIds.Contains(release.Id));
        var credits = await ActiveLatest(context.ReleaseCredits)
            .Join(releases,
                credit => new { Id = EF.Property<Guid>(credit, "ReleaseId"), Version = EF.Property<long>(credit, "ReleaseVersion") },
                release => new { release.Id, release.Version },
                (credit, _) => new PublicWorkCredit(credit.PersonName, credit.Position, EF.Property<Guid?>(credit, "AccountId")))
            .Distinct().AsNoTracking().ToListAsync(cancellationToken);
        var teams = await ActiveLatest(context.ReleaseTeamMemberships)
            .Join(releases,
                membership => new { Id = EF.Property<Guid>(membership, "ReleaseId"), Version = EF.Property<long>(membership, "ReleaseVersion") },
                release => new { release.Id, release.Version },
                (membership, _) => membership)
            .Join(context.FanSubTeams,
                membership => new { Id = EF.Property<Guid>(membership, "TeamId"), Version = EF.Property<long>(membership, "TeamVersion") },
                team => new { Id = EF.Property<Guid>(team, VersionedColumns.Key), Version = EF.Property<long>(team, VersionedColumns.Version) },
                (membership, _) => membership)
            .Join(catalog.PublicTeams(),
                membership => EF.Property<Guid>(membership, "TeamId"),
                team => EF.Property<Guid>(team, VersionedColumns.Key),
                (_, team) => new PublicWorkTeam(
                    EF.Property<Guid>(team, VersionedColumns.Key), team.FullName, team.ShortCode))
            .Distinct().AsNoTracking().ToListAsync(cancellationToken);
        return Some(new PublicWorkContributors(
            teams.OrderBy(team => team.Name, StringComparer.OrdinalIgnoreCase).ThenBy(team => team.Id).ToArray(),
            credits.OrderBy(credit => credit.PersonName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(credit => credit.Position, StringComparer.OrdinalIgnoreCase)
                .ThenBy(credit => credit.PersonName, StringComparer.Ordinal)
                .ThenBy(credit => credit.Position, StringComparer.Ordinal)
                .ThenBy(credit => credit.AccountId).ToArray()));
    }

    private IQueryable<TEntity> ActiveLatest<TEntity>(IQueryable<TEntity> rows) where TEntity : class =>
        context.InDeletionState(rows, DeletionState.Active).LatestOf(rows);
}
