using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Queries;

public sealed class StatQueries(ISportContext context) : ListingQueries<Stat, StatListing>(context)
{
    private sealed class StatRow(Guid key, Guid seasonId, Guid statTypeId, Guid subjectId, double value)
    {
        public Guid Key { get; } = key;
        public Guid SeasonId { get; } = seasonId;
        public Guid StatTypeId { get; } = statTypeId;
        public Guid SubjectId { get; } = subjectId;
        public double Value { get; } = value;
    }

    protected override IQueryable<Stat> Set => Context.Stats;

    protected override IOrderedQueryable<Stat> Order(IQueryable<Stat> rows) =>
        rows.OrderByDescending(stat => stat.Value)
            .ThenBy(stat => EF.Property<Guid>(stat, VersionedColumns.Key));

    protected override IQueryable<Stat> Narrow(IQueryable<Stat> rows, SportFilter filter, Option<string> term)
    {
        var statTypes = Context.ActiveLatest(Context.StatTypes);
        var players = Context.ActiveLatest(Context.Players);
        var teams = Context.ActiveLatest(Context.Teams);

        return rows
            .Narrowed(filter.Season, id => stat => EF.Property<Guid>(stat, "SeasonId") == id)
            .Narrowed(filter.StatType, id => stat => EF.Property<Guid>(stat, "StatTypeId") == id)
            .Narrowed(filter.Player, id => stat => EF.Property<Guid>(stat, "SubjectId") == id)
            .Narrowed(filter.Team, id => stat => EF.Property<Guid>(stat, "SubjectId") == id)
            .Narrowed(
                filter.Scope,
                scope => stat => statTypes.Any(statType =>
                    EF.Property<Guid>(statType, VersionedColumns.Key) == EF.Property<Guid>(stat, "StatTypeId") && statType.Scope == scope))
            .Narrowed(
                filter.Discipline,
                id => stat => statTypes.Any(statType =>
                    EF.Property<Guid>(statType, VersionedColumns.Key) == EF.Property<Guid>(stat, "StatTypeId")
                    && EF.Property<Guid>(statType, "DisciplineId") == id))
            .Narrowed(
                term,
                text => stat => statTypes.Any(statType =>
                                    EF.Property<Guid>(statType, VersionedColumns.Key) == EF.Property<Guid>(stat, "StatTypeId")
                                    && statType.Name.ToLower().Contains(text))
                                || players.Any(player =>
                                    EF.Property<Guid>(player, VersionedColumns.Key) == EF.Property<Guid>(stat, "SubjectId")
                                    && ((player.FirstName + " " + player.LastName).ToLower().Contains(text)
                                        || (player.LastName + " " + player.FirstName).ToLower().Contains(text)))
                                || teams.Any(team =>
                                    EF.Property<Guid>(team, VersionedColumns.Key) == EF.Property<Guid>(stat, "SubjectId")
                                    && team.Name.ToLower().Contains(text)));
    }

    protected override async Task<IReadOnlyList<StatListing>> Present(
        IReadOnlyList<Keyed<Stat>> rows,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var keys = rows.Select(row => row.Key).ToArray();
        var relations = await Context.Stats.LatestOf(Context.Stats)
            .Where(stat => keys.Contains(EF.Property<Guid>(stat, VersionedColumns.Key)))
            .Select(stat => new StatRow(
                EF.Property<Guid>(stat, VersionedColumns.Key),
                EF.Property<Guid>(stat, "SeasonId"),
                EF.Property<Guid>(stat, "StatTypeId"),
                EF.Property<Guid>(stat, "SubjectId"),
                stat.Value))
            .ToListAsync(cancellationToken);
        var statTypes = await Lookups.StatTypes(relations.Select(row => row.StatTypeId), cancellationToken);
        var seasons = await Lookups.Seasons(relations.Select(row => row.SeasonId), cancellationToken);
        var subjects = await Lookups.SubjectNames(
            relations.Select(row => (
                row.SubjectId,
                statTypes.Find(row.StatTypeId).Map(statType => statType.Scope).GetOrElse(StatScope.Player))),
            cancellationToken);

        return rows
            .Select(row =>
            {
                var relation = relations.Single(value => value.Key == row.Key);
                var statType = statTypes.Find(relation.StatTypeId);
                var scope = statType.Map(value => value.Scope).GetOrElse(StatScope.Player);
                var subject = subjects.GetValueOrDefault((relation.SubjectId, scope));

                return new StatListing(
                    row.Key,
                    relation.SeasonId,
                    seasons.Find(relation.SeasonId).Map(season => season.Name).GetOrElse(string.Empty),
                    relation.StatTypeId,
                    statType.Map(value => value.Name).GetOrElse(string.Empty),
                    statType.Map(value => value.Abbreviation).GetOrElse(string.Empty),
                    scope,
                    relation.SubjectId,
                    subject?.Name ?? string.Empty,
                    subject?.FirstName.Match<string?>(() => null, value => value),
                    subject?.LastName.Match<string?>(() => null, value => value),
                    relation.Value,
                    state == DeletionState.Deleted);
            })
            .ToList();
    }
}
