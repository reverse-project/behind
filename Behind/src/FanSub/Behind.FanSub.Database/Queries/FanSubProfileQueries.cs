using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubProfileQueries(IFanSubContext context) : IFanSubProfileQueries
{
    public async Task<FanSubProfile> Find(Guid accountId, CancellationToken cancellationToken = default)
    {
        var registrations = context.FanSubTeamRegistrationRequests
            .LatestOf(context.FanSubTeamRegistrationRequests)
            .Where(request => request.Status == FanSubTeamRegistrationStatus.Approved);
        var teams = await ActiveLatest(context.FanSubTeamMemberAccountLinks)
            .Where(link => EF.Property<Guid>(link, "AccountId") == accountId
                           && (link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                               || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending))
            .Join(
                ActiveLatest(context.FanSubTeams),
                link => new
                {
                    Id = EF.Property<Guid>(link, "TeamId"),
                    Version = EF.Property<long>(link, "TeamVersion")
                },
                team => new
                {
                    Id = EF.Property<Guid>(team, VersionedColumns.Key),
                    Version = EF.Property<long>(team, VersionedColumns.Version)
                },
                (link, team) => new { Link = link, Team = team })
            .Join(
                registrations,
                row => new
                {
                    Id = EF.Property<Guid>(row.Link, "TeamId"),
                    Version = EF.Property<long>(row.Link, "TeamVersion")
                },
                registration => new
                {
                    Id = EF.Property<Guid>(registration, "TeamId"),
                    Version = EF.Property<long>(registration, "TeamVersion")
                },
                (row, _) => new
                {
                    Id = EF.Property<Guid>(row.Team, VersionedColumns.Key),
                    Name = row.Team.FullName,
                    row.Team.ShortCode
                })
            .Distinct()
            .OrderBy(team => team.Name)
            .ThenBy(team => team.Id)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var published = context.Releases.Where(release => release.Status == ReleaseStatus.Published);
        var credits = await ActiveLatest(context.ReleaseCredits)
            .Where(credit => EF.Property<Guid?>(credit, "AccountId") == accountId)
            .Join(
                context.InDeletionState(published, DeletionState.Active).LatestOf(published),
                credit => new
                {
                    Id = EF.Property<Guid>(credit, "ReleaseId"),
                    Version = EF.Property<long>(credit, "ReleaseVersion")
                },
                release => new
                {
                    Id = EF.Property<Guid>(release, VersionedColumns.Key),
                    Version = EF.Property<long>(release, VersionedColumns.Version)
                },
                (credit, release) => new { Credit = credit, Release = release })
            .Join(
                ActiveLatest(context.WorkUnits),
                row => EF.Property<Guid>(row.Release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (row, unit) => new { row.Credit, Unit = unit })
            .Join(
                ActiveLatest(context.Works),
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Credit, Work = work })
            .Join(
                ActiveLatest(context.IntellectualProperties),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new
                {
                    PropertyId = EF.Property<Guid>(property, VersionedColumns.Key),
                    PropertyName = property.Name,
                    WorkId = EF.Property<Guid>(row.Work, VersionedColumns.Key),
                    WorkName = row.Work.Name,
                    row.Credit.Scope
                })
            .Distinct()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var properties = credits
            .GroupBy(credit => (credit.PropertyId, credit.PropertyName))
            .OrderBy(group => group.Key.PropertyName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Key.PropertyId)
            .Select(group => new FanSubProfileProperty(
                group.Key.PropertyId,
                group.Key.PropertyName,
                group.Where(credit => credit.Scope != ReleaseCreditScope.IntellectualProperty)
                    .Select(credit => new FanSubProfileWork(credit.WorkId, credit.WorkName))
                    .Distinct()
                    .OrderBy(work => work.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(work => work.Id)
                    .ToArray()))
            .ToArray();

        return new FanSubProfile(
            teams.Select(team => new FanSubProfileTeam(team.Id, team.Name, team.ShortCode)).ToArray(),
            properties);
    }

    private IQueryable<TEntity> ActiveLatest<TEntity>(IQueryable<TEntity> rows)
        where TEntity : class =>
        context.InDeletionState(rows, DeletionState.Active).LatestOf(rows);
}
