using System.Linq.Expressions;
using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Queries;

public sealed class TeamQueries(ISportContext context) : ListingQueries<Team, TeamListing>(context)
{
    protected override IQueryable<Team> Set => Context.Teams;

    protected override Option<Expression<Func<Team, string>>> Label => LabelledBy(team => team.Name);

    protected override IOrderedQueryable<Team> Order(IQueryable<Team> rows) =>
        rows.OrderBy(team => team.Name.ToLower())
            .ThenBy(team => EF.Property<Guid>(team, VersionedColumns.Key));

    protected override IQueryable<Team> Narrow(IQueryable<Team> rows, SportFilter filter, Option<string> term)
    {
        var memberships = Context.ActiveLatest(Context.PlayerSeasons);

        return rows
            .Narrowed(filter.Discipline, id => team => EF.Property<Guid>(team, "DisciplineId") == id)
            .Narrowed(
                filter.Season,
                season => team => memberships.Any(membership =>
                    EF.Property<Guid>(membership, "SeasonId") == season
                    && EF.Property<Guid>(membership, "TeamId") == EF.Property<Guid>(team, VersionedColumns.Key)))
            .Narrowed(
                term,
                text => team => team.Name.ToLower().Contains(text)
                                || (team.ShortName != null && team.ShortName.ToLower().Contains(text))
                                || (team.City != null && team.City.ToLower().Contains(text))
                                || (team.Country != null && team.Country.ToLower().Contains(text)));
    }

    protected override async Task<IReadOnlyList<TeamListing>> Present(
        IReadOnlyList<Keyed<Team>> rows,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var keys = rows.Select(row => row.Key).ToArray();
        var relations = await Context.Teams.LatestOf(Context.Teams)
            .Where(team => keys.Contains(EF.Property<Guid>(team, VersionedColumns.Key)))
            .Select(team => new
            {
                Key = EF.Property<Guid>(team, VersionedColumns.Key),
                DisciplineId = EF.Property<Guid>(team, "DisciplineId"),
                LogoId = EF.Property<Guid?>(team, "LogoId")
            })
            .ToDictionaryAsync(row => row.Key, cancellationToken);
        var disciplines = await Lookups.Disciplines(relations.Values.Select(row => row.DisciplineId), cancellationToken);

        return rows
            .Select(row => new TeamListing(
                row.Key,
                relations[row.Key].DisciplineId,
                disciplines.Find(relations[row.Key].DisciplineId).Map(discipline => discipline.Name).GetOrElse(string.Empty),
                row.Entity.Name,
                row.Entity.ShortName,
                row.Entity.City,
                row.Entity.Country,
                row.Entity.FoundedYear,
                row.Entity.Description,
                relations[row.Key].LogoId,
                state == DeletionState.Deleted))
            .ToList();
    }
}
