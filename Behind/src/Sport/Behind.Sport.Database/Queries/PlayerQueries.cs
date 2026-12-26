using System.Linq.Expressions;
using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Queries;

public sealed class PlayerQueries(ISportContext context, TimeProvider time)
    : ListingQueries<Player, PlayerListing>(context)
{
    private sealed class PlayerRelations(Guid disciplineId, Guid? positionId)
    {
        public Guid DisciplineId { get; } = disciplineId;
        public Guid? PositionId { get; } = positionId;
    }

    private sealed class MembershipRow(Guid key, Guid playerId, Guid seasonId, Guid teamId, Guid? pictureId)
    {
        public Guid Key { get; } = key;
        public Guid PlayerId { get; } = playerId;
        public Guid SeasonId { get; } = seasonId;
        public Guid TeamId { get; } = teamId;
        public Guid? PictureId { get; } = pictureId;
    }

    protected override IQueryable<Player> Set => Context.Players;

    protected override Option<Expression<Func<Player, string>>> Label => LabelledBy(player => player.LastName);

    protected override IOrderedQueryable<Player> Order(IQueryable<Player> rows) =>
        rows.OrderBy(player => player.LastName.ToLower())
            .ThenBy(player => player.FirstName.ToLower())
            .ThenBy(player => EF.Property<Guid>(player, VersionedColumns.Key));

    protected override IQueryable<Player> Narrow(IQueryable<Player> rows, SportFilter filter, Option<string> term)
    {
        var memberships = Context.ActiveLatest(Context.PlayerSeasons)
            .Narrowed(filter.Team, team => membership => EF.Property<Guid>(membership, "TeamId") == team)
            .Narrowed(filter.Season, season => membership => EF.Property<Guid>(membership, "SeasonId") == season);
        var scoped = !filter.Team.IsNone() || !filter.Season.IsNone();

        return rows
            .Narrowed(filter.Discipline, id => player => EF.Property<Guid>(player, "DisciplineId") == id)
            .Narrowed(filter.Position, id => player => EF.Property<Guid?>(player, "PositionId") == id)
            .Narrowed(
                scoped ? Some(true) : None,
                _ => player => memberships.Any(membership =>
                    EF.Property<Guid>(membership, "PlayerId") == EF.Property<Guid>(player, VersionedColumns.Key)))
            .Narrowed(
                term,
                text => player => (player.FirstName + " " + player.LastName).ToLower().Contains(text)
                                  || (player.LastName + " " + player.FirstName).ToLower().Contains(text)
                                  || (player.Nationality != null && player.Nationality.ToLower().Contains(text)));
    }

    protected override async Task<IReadOnlyList<PlayerListing>> Present(
        IReadOnlyList<Keyed<Player>> rows,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var keys = rows.Select(row => row.Key).ToList();
        var memberships = await Context.ActiveLatest(Context.PlayerSeasons)
            .Where(membership => keys.Contains(EF.Property<Guid>(membership, "PlayerId")))
            .ToKeyedAsync(cancellationToken);

        var ids = await Context.Players.LatestOf(Context.Players)
            .Where(player => keys.Contains(EF.Property<Guid>(player, VersionedColumns.Key)))
            .Select(player => new
            {
                Key = EF.Property<Guid>(player, VersionedColumns.Key),
                DisciplineId = EF.Property<Guid>(player, "DisciplineId"),
                PositionId = EF.Property<Guid?>(player, "PositionId")
            })
            .ToDictionaryAsync(row => row.Key, row => new PlayerRelations(row.DisciplineId, row.PositionId), cancellationToken);
        var membershipIds = await Context.PlayerSeasons.LatestOf(Context.PlayerSeasons)
            .Where(membership => memberships.Select(row => row.Key).Contains(EF.Property<Guid>(membership, VersionedColumns.Key)))
            .Select(membership => new MembershipRow(
                EF.Property<Guid>(membership, VersionedColumns.Key),
                EF.Property<Guid>(membership, "PlayerId"),
                EF.Property<Guid>(membership, "SeasonId"),
                EF.Property<Guid>(membership, "TeamId"),
                EF.Property<Guid?>(membership, "PictureId")))
            .ToListAsync(cancellationToken);
        var disciplines = await Lookups.Disciplines(ids.Values.Select(row => row.DisciplineId), cancellationToken);
        var positions = await Lookups.Positions(ids.Values.Where(row => row.PositionId.HasValue).Select(row => row.PositionId!.Value), cancellationToken);
        var seasons = await Lookups.Seasons(membershipIds.Select(row => row.SeasonId), cancellationToken);
        var teams = await Lookups.Teams(membershipIds.Select(row => row.TeamId), cancellationToken);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

        var recent = membershipIds
            .GroupBy(membership => membership.PlayerId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderByDescending(membership =>
                        seasons.Find(membership.SeasonId).Map(season => season.Recency).GetOrElse(DateOnly.MinValue))
                    .ThenByDescending(membership => membership.Key)
                    .Select(membership => membership)
                    .ToList());

        return rows
            .Select(row => Listing(row, ids[row.Key], state, today, disciplines, positions, teams, recent.GetValueOrDefault(row.Key) ?? []))
            .ToList();
    }

    private static PlayerListing Listing(
        Keyed<Player> row,
        PlayerRelations relations,
        DeletionState state,
        DateOnly today,
        IReadOnlyDictionary<Guid, Discipline> disciplines,
        IReadOnlyDictionary<Guid, Position> positions,
        IReadOnlyDictionary<Guid, Team> teams,
        IReadOnlyList<MembershipRow> memberships)
    {
        var player = row.Entity;
        var current = memberships.FirstOrDefault();

        return new PlayerListing(
            row.Key,
            relations.DisciplineId,
            disciplines.Find(relations.DisciplineId).Map(discipline => discipline.Name).GetOrElse(string.Empty),
            player.FirstName,
            player.LastName,
            player.BirthDate,
            player.BirthDate?.AgeOn(today),
            player.Nationality,
            relations.PositionId,
            positions.Find(relations.PositionId.ToOption()).Match<string?>(() => null, position => position.Name),
            player.HeightCm,
            player.WeightKg,
            player.DominantSide,
            player.Biography,
            current?.TeamId,
            teams.Find(current is null ? None : Some(current.TeamId))
                .Match<string?>(() => null, team => team.Name),
            memberships.Select(membership => membership.PictureId).OfType<Guid>().Select(SportFileTypes.PlayerImage).FirstOrDefault(),
            state == DeletionState.Deleted);
    }
}
